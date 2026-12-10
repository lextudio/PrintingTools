using System.Net.Http.Headers;
using System.Net.Sockets;

namespace PrintingTools.Cups.Ipp;

/// <summary>An IPP operation that the server rejected (status 0x0400 and above) or that could not be completed.</summary>
public sealed class IppException : Exception
{
    public IppException(ushort status, string message) : base(message) => Status = status;

    /// <summary>Gets the IPP status code, or 0 when the failure happened before an IPP response (HTTP/transport).</summary>
    public ushort Status { get; }
}

/// <summary>Sends IPP requests to a CUPS server over HTTP (<c>application/ipp</c>).</summary>
public sealed class IppClient : IDisposable
{
    public static readonly Uri DefaultEndpoint = new("http://localhost:631/");

    // macOS starts cupsd on demand through the first path and listens on no TCP port until then; the others are Linux.
    private static readonly string[] DefaultSocketPaths = { "/private/var/run/cupsd", "/run/cups/cups.sock", "/var/run/cups/cups.sock" };

    private readonly HttpClient _http;
    private readonly bool _ownsHttp;
    private int _requestId;

    /// <param name="endpoint">The CUPS server root, for example <c>http://localhost:631/</c>.</param>
    /// <param name="httpClient">Optional client; when omitted one with a 30 second timeout is created.</param>
    /// <param name="unixSocketPath">
    /// The CUPS domain socket to connect through; TCP to <paramref name="endpoint"/> is the fallback when it refuses. When
    /// neither this, an endpoint nor a client is given, the socket comes from <see cref="ResolveSocketPathFromEnvironment"/>.
    /// Ignored when <paramref name="httpClient"/> is supplied, because that client owns its connections.
    /// </param>
    public IppClient(Uri? endpoint = null, HttpClient? httpClient = null, string? unixSocketPath = null)
    {
        UnixSocketPath = httpClient is not null ? null : unixSocketPath ?? (endpoint is null ? ResolveSocketPathFromEnvironment() : null);
        Endpoint = endpoint ?? ResolveEndpointFromEnvironment();
        _ownsHttp = httpClient is null;
        _http = httpClient ?? CreateHttpClient(UnixSocketPath);
    }

    public Uri Endpoint { get; }

    /// <summary>Gets the domain socket this client connects through, or <see langword="null"/> when it only uses TCP.</summary>
    public string? UnixSocketPath { get; }

    /// <summary>
    /// The domain socket of the local CUPS server: <c>CUPS_SERVER</c> when it is a path, nothing when it names a host,
    /// and otherwise the first well-known socket that exists.
    /// </summary>
    public static string? ResolveSocketPathFromEnvironment()
    {
        var server = Environment.GetEnvironmentVariable("CUPS_SERVER");
        if (!string.IsNullOrWhiteSpace(server))
        {
            return server.StartsWith('/') ? server : null;
        }

        return OperatingSystem.IsWindows() ? null : DefaultSocketPaths.FirstOrDefault(File.Exists);
    }

    private static HttpClient CreateHttpClient(string? socketPath)
    {
        var timeout = TimeSpan.FromSeconds(30);
        if (socketPath is null)
        {
            return new HttpClient { Timeout = timeout };
        }

        var handler = new SocketsHttpHandler
        {
            UseProxy = false, // a proxy would receive the request instead of the local socket
            ConnectCallback = async (context, cancellationToken) =>
            {
                var local = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
                try
                {
                    await local.ConnectAsync(new UnixDomainSocketEndPoint(socketPath), cancellationToken).ConfigureAwait(false);
                    return new NetworkStream(local, ownsSocket: true);
                }
                catch (SocketException)
                {
                    local.Dispose(); // stale or forbidden socket file: the server may still listen on TCP
                }
                catch
                {
                    local.Dispose();
                    throw;
                }

                var tcp = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
                try
                {
                    await tcp.ConnectAsync(context.DnsEndPoint, cancellationToken).ConfigureAwait(false);
                    return new NetworkStream(tcp, ownsSocket: true);
                }
                catch
                {
                    tcp.Dispose();
                    throw;
                }
            },
        };
        return new HttpClient(handler) { Timeout = timeout };
    }

    /// <summary>Honours <c>CUPS_SERVER</c> (host or host:port) and otherwise uses localhost:631.</summary>
    public static Uri ResolveEndpointFromEnvironment()
    {
        var server = Environment.GetEnvironmentVariable("CUPS_SERVER");
        if (string.IsNullOrWhiteSpace(server) || server.StartsWith('/'))
        {
            return DefaultEndpoint; // empty, or a unix-domain-socket path (see ResolveSocketPathFromEnvironment): the URI still names localhost
        }

        var hostPort = server.Contains(':') ? server : server + ":631";
        return Uri.TryCreate("http://" + hostPort + "/", UriKind.Absolute, out var uri) ? uri : DefaultEndpoint;
    }

    /// <summary>Creates a request message with the mandatory operation attributes already filled in.</summary>
    public IppMessage CreateRequest(IppOperation operation, string? printerUri = null)
    {
        var message = new IppMessage { Code = (ushort)operation, RequestId = Interlocked.Increment(ref _requestId) };
        var group = new IppAttributeGroup(IppTag.OperationAttributes);
        group.Attributes.Add(new IppAttribute("attributes-charset", IppTag.Charset, IppValue.FromString("utf-8", IppTag.Charset)));
        group.Attributes.Add(new IppAttribute("attributes-natural-language", IppTag.NaturalLanguage, IppValue.FromString("en", IppTag.NaturalLanguage)));
        if (printerUri is not null)
        {
            group.Attributes.Add(new IppAttribute("printer-uri", IppTag.Uri, IppValue.FromString(printerUri, IppTag.Uri)));
        }

        message.Groups.Add(group);
        return message;
    }

    /// <summary>The IPP URI of a queue as CUPS addresses it: <c>ipp://localhost/printers/NAME</c>.</summary>
    public string GetPrinterUri(string printerName) =>
        $"ipp://{Endpoint.Host}:{Endpoint.Port}/printers/{Uri.EscapeDataString(printerName)}";

    /// <summary>Sends a request to the CUPS root (server-level operations).</summary>
    public Task<IppMessage> SendAsync(IppMessage request, CancellationToken cancellationToken = default) =>
        SendAsync(request, new Uri(Endpoint, "/"), cancellationToken);

    /// <summary>Sends a request to the queue's HTTP path (<c>/printers/NAME</c>).</summary>
    public Task<IppMessage> SendToPrinterAsync(IppMessage request, string printerName, CancellationToken cancellationToken = default) =>
        SendAsync(request, new Uri(Endpoint, "/printers/" + Uri.EscapeDataString(printerName)), cancellationToken);

    private async Task<IppMessage> SendAsync(IppMessage request, Uri target, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        using var content = new ByteArrayContent(IppCodec.Encode(request));
        content.Headers.ContentType = new MediaTypeHeaderValue("application/ipp");
        HttpResponseMessage response;
        byte[] bytes;
        try
        {
            response = await _http.PostAsync(target, content, cancellationToken).ConfigureAwait(false);
            bytes = await response.Content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException ex) when (!cancellationToken.IsCancellationRequested)
        {
            // HttpClient reports its own timeout as a cancellation; the caller did not cancel, so this is a failure.
            throw new HttpRequestException($"CUPS at {target.Host}:{target.Port} did not answer in time.", ex);
        }

        using var _ = response;

        if (!response.IsSuccessStatusCode && bytes.Length < 9)
        {
            throw new IppException(0, $"CUPS at {target.Host}:{target.Port} answered HTTP {(int)response.StatusCode} {response.ReasonPhrase}.");
        }

        IppMessage message;
        try
        {
            message = IppCodec.Decode(bytes);
        }
        catch (FormatException ex)
        {
            throw new IppException(0, $"CUPS at {target.Host}:{target.Port} sent an unreadable IPP response: {ex.Message}");
        }

        if (!message.IsSuccess)
        {
            var text = message.Group(IppTag.OperationAttributes)?.GetString("status-message");
            throw new IppException(message.Code, $"IPP status 0x{message.Code:X4}{(text is null ? string.Empty : ": " + text)}.");
        }

        return message;
    }

    public void Dispose()
    {
        if (_ownsHttp)
        {
            _http.Dispose();
        }
    }
}
