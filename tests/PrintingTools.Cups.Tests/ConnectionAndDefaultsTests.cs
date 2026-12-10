using System.Net;
using System.Net.Sockets;
using PrintingTools.Core;
using PrintingTools.Cups.Ipp;
using Xunit;

namespace PrintingTools.Cups.Tests;

public class ConnectionAndDefaultsTests
{
    // Nothing listens here.
    private static readonly Uri DeadEndpoint = new("http://127.0.0.1:1/");

    private static CupsPrintAdapter Adapter(FakeCupsServer server, string? userDefault) =>
        new(new IppClient(server.Endpoint), new PdfRenderService(), null, null, () => userDefault);

    [Fact]
    public async Task RequestsGoThroughTheDomainSocketWhenOneIsGiven()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        using var server = new FakeCupsServer();
        // Short path: sun_path holds about 100 bytes, less than a macOS per-user temp path plus a GUID may need.
        var path = Path.Combine("/tmp", "pt" + Guid.NewGuid().ToString("N")[..8] + ".sock");
        using var listener = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        listener.Bind(new UnixDomainSocketEndPoint(path));
        listener.Listen();
        var forwarding = ForwardOneConnectionAsync(listener, server.Endpoint.Port);
        try
        {
            // The fake only answers to its own Host header, so the endpoint names it; the forwarder proves the socket was used.
            using var client = new IppClient(server.Endpoint, unixSocketPath: path);
            Assert.Equal(path, client.UnixSocketPath);

            var response = await client.SendAsync(client.CreateRequest(IppOperation.CupsGetDefault));
            Assert.Equal("office", response.Group(IppTag.PrinterAttributes)!.GetString("printer-name"));
            Assert.True(await forwarding.WaitAsync(TimeSpan.FromSeconds(5)));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task AnUnusableSocketFallsBackToTcp()
    {
        using var server = new FakeCupsServer();
        using var client = new IppClient(server.Endpoint, unixSocketPath: "/nonexistent/cups.sock");
        var response = await client.SendAsync(client.CreateRequest(IppOperation.CupsGetDefault));
        Assert.Equal("office", response.Group(IppTag.PrinterAttributes)!.GetString("printer-name"));
    }

    [Fact]
    public async Task NeitherSocketNorTcpReportsAnHttpFailure()
    {
        using var client = new IppClient(DeadEndpoint, unixSocketPath: "/nonexistent/cups.sock");
        await Assert.ThrowsAsync<HttpRequestException>(() => client.SendAsync(client.CreateRequest(IppOperation.CupsGetDefault)));
    }

    [Fact]
    public void AnExplicitEndpointOrClientNeverPicksUpTheLocalSocket()
    {
        Assert.Null(new IppClient(DeadEndpoint).UnixSocketPath);
        using var http = new HttpClient();
        Assert.Null(new IppClient(httpClient: http).UnixSocketPath);
    }

    [Theory]
    [InlineData("gone")] // not on this server
    [InlineData(null)]
    public async Task TheServersDefaultAppliesWhenTheUsersIsMissing(string? userDefault)
    {
        using var server = new FakeCupsServer();
        Assert.True(Assert.Single(await Adapter(server, userDefault).GetPrintersAsync()).IsDefault);
    }

    [Fact]
    public async Task TheUsersDefaultCoversAServerWithoutADefault()
    {
        using var server = new FakeCupsServer(failOperation: (ushort)IppOperation.CupsGetDefault);
        Assert.False(Assert.Single(await Adapter(server, null).GetPrintersAsync()).IsDefault);
        Assert.True(Assert.Single(await Adapter(server, "office").GetPrintersAsync()).IsDefault);
    }

    [Theory]
    [InlineData("Office Laser")] // the name GetPrintersAsync shows
    [InlineData("office")]       // the queue name lpstat shows
    public async Task EitherPrinterNameAddressesTheQueue(string name)
    {
        using var server = new FakeCupsServer();
        var manager = new PrintManager(new DefaultPrintAdapterResolver(new PrintingToolsOptions { AdapterFactory = () => Adapter(server, null) }), new PrintingToolsOptions());
        var session = await manager.RequestSessionAsync(new PrintRequest(PrintDocument.FromContent(new StubContent()))
        {
            Options = new PrintOptions { PrinterName = name, ShowPrintDialog = false },
        });

        await manager.PrintAsync(session);

        lock (server.Requests)
        {
            var job = Assert.Single(server.Requests, r => r.Operation == (ushort)IppOperation.PrintJob);
            Assert.Equal("/printers/office", job.Path);
        }
    }

    [Fact]
    public void UserDefaultFollowsTheLibcupsOrder()
    {
        var file = Path.GetTempFileName();
        try
        {
            File.WriteAllText(file, "Dest other sides=one-sided\nDefault lab/draft media=iso_a4_210x297mm\n");
            string? Find(params (string Name, string Value)[] variables) =>
                CupsUserDefaults.GetDefaultPrinter(n => variables.FirstOrDefault(v => v.Name == n).Value, new[] { "/nonexistent/lpoptions", file });

            Assert.Equal("first", Find(("LPDEST", "first"), ("PRINTER", "second")));
            Assert.Equal("second", Find(("PRINTER", "second")));
            Assert.Equal("lab", Find(("PRINTER", "lp")));
            Assert.Equal("lab", Find());
            Assert.Null(CupsUserDefaults.GetDefaultPrinter(_ => null, new[] { "/nonexistent/lpoptions" }));
        }
        finally
        {
            File.Delete(file);
        }
    }

    private static async Task<bool> ForwardOneConnectionAsync(Socket listener, int port)
    {
        using var incoming = await listener.AcceptAsync();
        using var outgoing = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        await outgoing.ConnectAsync(IPAddress.Loopback, port);
        await using var a = new NetworkStream(incoming);
        await using var b = new NetworkStream(outgoing);
        var buffer = new byte[65536];
        var upstream = a.CopyToAsync(b);
        var read = await b.ReadAsync(buffer);
        await a.WriteAsync(buffer.AsMemory(0, read));
        var rest = b.CopyToAsync(a);
        _ = Task.WhenAll(upstream, rest).ContinueWith(t => t.Exception, TaskScheduler.Default);
        await Task.Delay(50);
        return read > 0;
    }
}
