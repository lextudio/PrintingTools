using PrintingTools.Core;
using PrintingTools.Core.Geometry;
using PrintingTools.Core.Rendering;
using PrintingTools.Cups.Ipp;
using Xunit;

namespace PrintingTools.Cups.Tests;

internal sealed class StubContent : IPrintContent
{
    public Rect Bounds => new(0, 0, 200, 100);

    public PrintLayoutHints? LayoutHints => null;
}

internal sealed class PdfRenderService : IPrintRenderService
{
    public static readonly byte[] Pdf = System.Text.Encoding.ASCII.GetBytes("%PDF-1.7 fake");

    public bool CanRender(IPrintContent content) => content is StubContent or BlankPageContent;

    public IReadOnlyList<PrintPreviewImage> RenderBitmaps(IReadOnlyList<PrintPage> pages, Vector targetDpi, CancellationToken cancellationToken = default) =>
        pages.Select(p => new PrintPreviewImage(p.Metrics!.PagePixelSize, new byte[p.Metrics.PagePixelSize.Width * p.Metrics.PagePixelSize.Height * 4])).ToList();

    public byte[] CreateXps(IReadOnlyList<PrintPage> pages, CancellationToken cancellationToken = default) => Array.Empty<byte>();

    public byte[] CreatePdf(IReadOnlyList<PrintPage> pages, CancellationToken cancellationToken = default) => Pdf;
}

public class CupsAdapterTests
{
    private static PrintRequest Request() => new(PrintDocument.FromContent(new StubContent())) { Description = "Quarterly report" };

    private static CupsPrintAdapter Adapter(FakeCupsServer server, IPrintRenderService? render = null, TimeSpan? jobTimeout = null) =>
        new(new IppClient(server.Endpoint), render, TimeSpan.FromMilliseconds(20), jobTimeout, userDefault: () => null);

    private static Task<PrintJobEventKind> NextTerminal(PrintSession session)
    {
        var tcs = new TaskCompletionSource<PrintJobEventKind>();
        session.JobStatusChanged += (_, e) =>
        {
            if (e.Kind is PrintJobEventKind.Completed or PrintJobEventKind.Failed or PrintJobEventKind.Cancelled)
            {
                tcs.TrySetResult(e.Kind);
            }
        };
        return tcs.Task.WaitAsync(TimeSpan.FromSeconds(10));
    }

    [Fact]
    public async Task ListsQueuesAndMarksTheServerDefault()
    {
        using var server = new FakeCupsServer();
        var printers = await Adapter(server).GetPrintersAsync();

        var printer = Assert.Single(printers);
        Assert.Equal("office", printer.Id.Value);
        Assert.Equal("Office Laser", printer.Name);
        Assert.True(printer.IsDefault);
        Assert.True(printer.IsLocal);
        Assert.Equal(new ushort[] { 0x4001, 0x4002 }, server.Operations());
    }

    [Fact]
    public async Task CapabilitiesComeFromGetPrinterAttributesForThatQueue()
    {
        using var server = new FakeCupsServer();
        var capabilities = await Adapter(server).GetCapabilitiesAsync("office");

        Assert.Equal(new[] { "Letter", "A4" }, capabilities.PageMediaSizes.Select(m => m.Size.Name));
        Assert.Equal(DuplexingSupport.LongEdge, capabilities.Duplexing);
        var request = Assert.Single(server.Requests);
        Assert.Equal("/printers/office", request.Path);
        Assert.Equal("ipp://127.0.0.1:" + server.Endpoint.Port + "/printers/office",
            request.Message.Group(IppTag.OperationAttributes)!.GetString("printer-uri"));
    }

    [Fact]
    public async Task ServerErrorsSurfaceAsIppExceptionsWithTheStatusCode()
    {
        using var server = new FakeCupsServer();
        var ex = await Assert.ThrowsAsync<IppException>(() => Adapter(server).GetCapabilitiesAsync("missing"));
        Assert.Equal(0x0406, ex.Status);
    }

    [Fact]
    public async Task SessionSelectsTheDefaultQueueAndSurvivesAnUnreachableServer()
    {
        using var server = new FakeCupsServer();
        var session = await Adapter(server).CreateSessionAsync(Request());
        Assert.Equal("office", session.Printer!.Id.Value);

        // Nothing listens on this port: the session is still usable for preview and PDF export.
        var dead = new CupsPrintAdapter(new IppClient(new Uri("http://127.0.0.1:1/")), null);
        var offlineSession = await dead.CreateSessionAsync(Request());
        Assert.Null(offlineSession.Printer);
    }

    [Fact]
    public async Task PrintValidatesThenSubmitsAPdfWithTheTicketAndReportsCompletion()
    {
        using var server = new FakeCupsServer();
        var adapter = Adapter(server, new PdfRenderService());
        var request = Request();
        request.Ticket = new PrintTicketModel(CommonPageMediaSizes.A4) { Copies = 2, Duplex = DuplexingMode.TwoSidedLongEdge, ColorMode = ColorMode.Monochrome };
        var session = await adapter.CreateSessionAsync(request);

        var events = new List<PrintJobEventKind>();
        var completed = new TaskCompletionSource();
        session.JobStatusChanged += (_, e) =>
        {
            lock (events)
            {
                events.Add(e.Kind);
            }

            if (e.Kind == PrintJobEventKind.Completed)
            {
                completed.TrySetResult();
            }
        };

        await adapter.PrintAsync(session);
        await completed.Task.WaitAsync(TimeSpan.FromSeconds(10));

        var ops = server.Operations();
        // Default + printer list (session creation), capabilities, validate, print, then polling until completed.
        Assert.Equal(new ushort[] { 0x4001, 0x4002, 0x000B, 0x0004, 0x0002 }, ops.Take(5));
        Assert.All(ops.Skip(5), op => Assert.Equal(0x0009, op));
        Assert.True(ops.Count >= 7);

        var print = server.Requests.Single(r => r.Operation == 0x0002);
        Assert.Equal(PdfRenderService.Pdf, print.Message.Document);
        var op = print.Message.Group(IppTag.OperationAttributes)!;
        Assert.Equal("application/pdf", op.GetString("document-format"));
        Assert.Equal("Quarterly report", op.GetString("job-name"));
        var job = print.Message.Group(IppTag.JobAttributes)!;
        Assert.Equal(2, job.GetInt32("copies"));
        Assert.Equal("two-sided-long-edge", job.GetString("sides"));
        Assert.Equal("monochrome", job.GetString("print-color-mode"));
        Assert.Equal("iso_a4_210x297mm", job.GetString("media"));
        Assert.Equal(new[] { PrintJobEventKind.Started, PrintJobEventKind.Completed }, events);
    }

    [Theory]
    [InlineData(7, PrintJobEventKind.Cancelled)]
    [InlineData(8, PrintJobEventKind.Failed)]
    [InlineData(5, PrintJobEventKind.Failed)] // never leaves "processing": the timeout reports failure
    public async Task MonitorReportsTerminalStatesAndGivesUpOnStuckJobs(int finalState, PrintJobEventKind expected)
    {
        using var server = new FakeCupsServer(jobState: finalState);
        var adapter = Adapter(server, new PdfRenderService(), jobTimeout: TimeSpan.FromMilliseconds(300));
        var session = await adapter.CreateSessionAsync(Request());
        var terminal = NextTerminal(session);

        await adapter.PrintAsync(session);

        Assert.Equal(expected, await terminal);
    }

    [Fact]
    public async Task ValidateJobRejectionRaisesFailedAndThrows()
    {
        using var server = new FakeCupsServer(failOperation: 0x0004);
        var adapter = Adapter(server, new PdfRenderService());
        var session = await adapter.CreateSessionAsync(Request());
        var failed = new TaskCompletionSource<PrintJobEventKind>();
        session.JobStatusChanged += (_, e) => failed.TrySetResult(e.Kind);

        await Assert.ThrowsAsync<IppException>(() => adapter.PrintAsync(session));

        Assert.Equal(PrintJobEventKind.Failed, await failed.Task.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.DoesNotContain((ushort)0x0002, server.Operations());
    }

    [Fact]
    public async Task TransportFailureDuringSubmissionRaisesFailed()
    {
        var server = new FakeCupsServer();
        var adapter = Adapter(server, new PdfRenderService());
        var session = await adapter.CreateSessionAsync(Request());
        var failed = new TaskCompletionSource<PrintJobEventKind>();
        session.JobStatusChanged += (_, e) => failed.TrySetResult(e.Kind);
        server.Dispose(); // the queue disappears between session creation and submission

        await Assert.ThrowsAnyAsync<Exception>(() => adapter.PrintAsync(session));

        Assert.Equal(PrintJobEventKind.Failed, await failed.Task.WaitAsync(TimeSpan.FromSeconds(5)));
    }

    [Fact]
    public async Task ServerTimeoutDuringSubmissionRaisesFailed()
    {
        using var server = new FakeCupsServer(hangOperation: 0x0004);
        using var http = new HttpClient { Timeout = TimeSpan.FromMilliseconds(300) };
        var adapter = new CupsPrintAdapter(new IppClient(server.Endpoint, http), new PdfRenderService(), jobPollInterval: TimeSpan.FromMilliseconds(20));
        var session = await adapter.CreateSessionAsync(Request());
        var failed = new TaskCompletionSource<PrintJobEventKind>();
        session.JobStatusChanged += (_, e) => failed.TrySetResult(e.Kind);

        await Assert.ThrowsAsync<HttpRequestException>(() => adapter.PrintAsync(session));

        Assert.Equal(PrintJobEventKind.Failed, await failed.Task.WaitAsync(TimeSpan.FromSeconds(5)));
    }

    [Fact]
    public async Task MonitoringSurvivesTheCallerTokenBeingCancelledAfterSubmission()
    {
        using var server = new FakeCupsServer();
        var adapter = Adapter(server, new PdfRenderService());
        var session = await adapter.CreateSessionAsync(Request());
        var terminal = NextTerminal(session);
        using var cts = new CancellationTokenSource();

        await adapter.PrintAsync(session, cts.Token);
        cts.Cancel();

        Assert.Equal(PrintJobEventKind.Completed, await terminal);
    }

    [Fact]
    public async Task SubmitDocumentValidatesThenSendsThePdfAndReturnsTheJobId()
    {
        using var server = new FakeCupsServer();
        var adapter = Adapter(server);
        var ticket = new PrintTicketModel(CommonPageMediaSizes.A4) { Copies = 3, Duplex = DuplexingMode.TwoSidedLongEdge, ColorMode = ColorMode.Color };

        var result = await adapter.SubmitDocumentAsync("office", PdfRenderService.Pdf, "application/pdf", "Report", ticket);

        Assert.Equal(7, result.JobId);
        Assert.Empty(result.Warnings); // everything asked for is supported
        // Capabilities, validate, print: no session, no rendering, no polling.
        Assert.Equal(new ushort[] { 0x000B, 0x0004, 0x0002 }, server.Operations());
        var print = server.Requests.Single(r => r.Operation == 0x0002);
        Assert.Equal(PdfRenderService.Pdf, print.Message.Document);
        Assert.Equal("Report", print.Message.Group(IppTag.OperationAttributes)!.GetString("job-name"));
        var job = print.Message.Group(IppTag.JobAttributes)!;
        Assert.Equal(3, job.GetInt32("copies"));
        Assert.Equal("two-sided-long-edge", job.GetString("sides"));
        Assert.Equal("iso_a4_210x297mm", job.GetString("media"));
    }

    [Fact]
    public async Task SubmitDocumentWithoutATicketUsesTheQueueDefaults()
    {
        using var server = new FakeCupsServer();

        var result = await Adapter(server).SubmitDocumentAsync("office", PdfRenderService.Pdf, "application/pdf", "");

        var print = server.Requests.Single(r => r.Operation == 0x0002);
        Assert.Equal("Print Job", print.Message.Group(IppTag.OperationAttributes)!.GetString("job-name"));
        var job = print.Message.Group(IppTag.JobAttributes)!;
        // The fake queue's media-default is Letter (not the ticket model's own A4 default), it is one-sided and colour first.
        Assert.Equal("na_letter_8.5x11in", job.GetString("media"));
        Assert.Equal("one-sided", job.GetString("sides"));
        Assert.Equal("color", job.GetString("print-color-mode"));
        Assert.Equal(1, job.GetInt32("copies"));
        Assert.Empty(result.Warnings);
    }

    [Fact]
    public async Task SubmitDocumentReportsWhatTheQueueForcedIntoAnotherValue()
    {
        using var server = new FakeCupsServer();
        var ticket = new PrintTicketModel(CommonPageMediaSizes.A4) { Duplex = DuplexingMode.TwoSidedShortEdge, Copies = 500, ColorMode = ColorMode.Color };

        var result = await Adapter(server).SubmitDocumentAsync("office", PdfRenderService.Pdf, "application/pdf", "x", ticket);

        // The fake queue has no short-edge duplex and caps copies at 99.
        Assert.Contains(result.Warnings, w => w.Code == "DuplexUnsupported");
        Assert.Contains(result.Warnings, w => w.Code == "CopiesUnsupported");
        var job = server.Requests.Single(r => r.Operation == 0x0002).Message.Group(IppTag.JobAttributes)!;
        Assert.Equal("one-sided", job.GetString("sides"));
    }

    [Fact]
    public async Task SubmitDocumentReportsValidateJobsUnsupportedAttributesAndStillPrints()
    {
        using var server = new FakeCupsServer(unsupportedAttributeOnValidate: 1);

        var result = await Adapter(server).SubmitDocumentAsync("office", PdfRenderService.Pdf, "application/pdf", "x");

        Assert.Contains(result.Warnings, w => w.Code == "IppUnsupportedAttribute" && w.Message.Contains("sides"));
        Assert.Contains((ushort)0x0002, server.Operations()); // CUPS substitutes the attribute: the job is still sent
        Assert.Equal(7, result.JobId);
    }

    [Fact]
    public async Task SubmitDocumentRefusesWhatItCannotSendBeforeAnyRequest()
    {
        using var server = new FakeCupsServer();
        var adapter = Adapter(server);

        await Assert.ThrowsAsync<NotSupportedException>(() => adapter.SubmitDocumentAsync("office", PdfRenderService.Pdf, "application/oxps", "x"));
        await Assert.ThrowsAsync<ArgumentException>(() => adapter.SubmitDocumentAsync("office", Array.Empty<byte>(), "application/pdf", "x"));
        Assert.Empty(server.Operations());
    }

    [Fact]
    public async Task SubmitDocumentRefusesAQueueThatDoesNotAcceptPdfBeforePrinting()
    {
        using var server = new FakeCupsServer(documentFormats: new[] { "application/vnd.cups-raster" });

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => Adapter(server).SubmitDocumentAsync("office", PdfRenderService.Pdf, "application/pdf", "x"));

        Assert.Contains("application/pdf", ex.Message);
        Assert.DoesNotContain((ushort)0x0002, server.Operations());
        Assert.DoesNotContain((ushort)0x0004, server.Operations());
    }

    [Fact]
    public async Task SubmitDocumentSurfacesAValidateJobRejection()
    {
        using var server = new FakeCupsServer(failOperation: 0x0004);

        await Assert.ThrowsAsync<IppException>(() => Adapter(server).SubmitDocumentAsync("office", PdfRenderService.Pdf, "application/pdf", "x"));

        Assert.DoesNotContain((ushort)0x0002, server.Operations());
    }

    [Fact]
    public async Task UnsupportedValidateAttributesBecomeTicketWarningsNotFailures()
    {
        using var server = new FakeCupsServer(unsupportedAttributeOnValidate: 1);
        var adapter = Adapter(server, new PdfRenderService());
        var session = await adapter.CreateSessionAsync(Request());

        await adapter.PrintAsync(session);

        Assert.Contains(session.Ticket.Warnings, w => w.Code == "IppUnsupportedAttribute" && w.Message.Contains("sides"));
        Assert.Contains(0x0002, server.Operations().Select(o => (int)o)); // the job was still submitted
    }

    [Fact]
    public async Task QueuesThatDoNotAcceptPdfAreRefusedBeforeAnythingIsSent()
    {
        using var server = new FakeCupsServer(documentFormats: new[] { "application/vnd.cups-raster" });
        var adapter = Adapter(server, new PdfRenderService());
        var session = await adapter.CreateSessionAsync(Request());

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => adapter.PrintAsync(session));

        Assert.Contains("application/pdf", ex.Message);
        Assert.DoesNotContain((ushort)0x0002, server.Operations());
        Assert.DoesNotContain((ushort)0x0004, server.Operations());
    }

    [Fact]
    public async Task PrintingWithoutARenderServiceFailsBeforeAnyJobRequest()
    {
        using var server = new FakeCupsServer();
        var adapter = Adapter(server);
        var session = await adapter.CreateSessionAsync(Request());

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => adapter.PrintAsync(session));

        Assert.Contains("IPrintRenderService", ex.Message);
        Assert.DoesNotContain((ushort)0x0002, server.Operations());
    }

    [Fact]
    public async Task PdfOutputPathExportsWithoutContactingTheQueue()
    {
        using var server = new FakeCupsServer();
        var adapter = Adapter(server, new PdfRenderService());
        var session = await adapter.CreateSessionAsync(Request());
        var directory = Path.Combine(Path.GetTempPath(), "pt-cups-" + Guid.NewGuid().ToString("N"));
        session.Options.PdfOutputPath = Path.Combine(directory, "sub", "out.pdf");
        session.Options.ShowPrintDialog = false;
        var before = server.Operations().Count;
        try
        {
            await adapter.PrintAsync(session);

            Assert.Equal(PdfRenderService.Pdf, await File.ReadAllBytesAsync(session.Options.PdfOutputPath));
            Assert.Equal(before, server.Operations().Count);
        }
        finally
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
    }

    [Fact]
    public void FactoryIsSupportedOnlyOnCupsPlatforms()
    {
        var factory = new CupsPrintAdapterFactory();
        Assert.Equal(OperatingSystem.IsLinux() || OperatingSystem.IsMacOS() || OperatingSystem.IsFreeBSD(), factory.IsSupported);
        Assert.Equal(factory.IsSupported, factory.CreateAdapter() is not null);
    }

    [Fact]
    public void EndpointHonoursCupsServerEnvironment()
    {
        var saved = Environment.GetEnvironmentVariable("CUPS_SERVER");
        try
        {
            Environment.SetEnvironmentVariable("CUPS_SERVER", "print.example:8631");
            Assert.Equal("http://print.example:8631/", IppClient.ResolveEndpointFromEnvironment().ToString());
            Environment.SetEnvironmentVariable("CUPS_SERVER", "print.example");
            Assert.Equal("http://print.example:631/", IppClient.ResolveEndpointFromEnvironment().ToString());
            Environment.SetEnvironmentVariable("CUPS_SERVER", "/var/run/cups/cups.sock");
            Assert.Equal(IppClient.DefaultEndpoint, IppClient.ResolveEndpointFromEnvironment());
        }
        finally
        {
            Environment.SetEnvironmentVariable("CUPS_SERVER", saved);
        }
    }

    [Fact]
    public async Task GetJobMapsStateAndPageCountsFromImpressions()
    {
        using var server = new FakeCupsServer(jobState: 5);
        var job = await Adapter(server).GetJobAsync("office", 7);

        Assert.NotNull(job);
        Assert.Equal(7, job!.Id);
        Assert.Equal("Report", job.Name);
        Assert.Equal(PrintJobState.Processing, job.State);
        Assert.Equal(10, job.TotalPages);
        Assert.Equal(7, job.PagesPrinted);
        Assert.Equal(7, job.Position);
    }

    [Fact]
    public async Task UnknownJobIsNull()
    {
        using var server = new FakeCupsServer();

        Assert.Null(await Adapter(server).GetJobAsync("office", 404));
    }

    [Fact]
    public async Task CancelJobSendsCancelJob()
    {
        using var server = new FakeCupsServer();

        await Adapter(server).CancelJobAsync("office", 7);

        var request = Assert.Single(server.Requests, r => r.Operation == (ushort)IppOperation.CancelJob);
        var user = request.Message.Group(IppTag.OperationAttributes)!.Find("requesting-user-name");
        Assert.NotNull(user);
        Assert.Equal(IppTag.NameWithoutLanguage, user!.Tag);
        Assert.Equal(Environment.UserName, user.First.AsString());
    }

    [Fact]
    public async Task CancelJobRefusalSurfacesAsIppException()
    {
        using var server = new FakeCupsServer(failOperation: (ushort)IppOperation.CancelJob);

        var ex = await Assert.ThrowsAsync<IppException>(() => Adapter(server).CancelJobAsync("office", 7));

        Assert.Equal(0x0400, ex.Status);
    }

    [Fact]
    public async Task NonNotFoundJobReadErrorThrows()
    {
        using var server = new FakeCupsServer(failOperation: (ushort)IppOperation.GetJobAttributes);

        var ex = await Assert.ThrowsAsync<IppException>(() => Adapter(server).GetJobAsync("office", 7));

        Assert.Equal(0x0400, ex.Status);
    }

    [Fact]
    public async Task MissingJobGroupThrows()
    {
        using var server = new FakeCupsServer();

        var ex = await Assert.ThrowsAsync<IppException>(() => Adapter(server).GetJobAsync("office", 405));

        Assert.Equal(0, ex.Status);
    }

    [Fact]
    public async Task GoneJobIsNull()
    {
        using var server = new FakeCupsServer();

        Assert.Null(await Adapter(server).GetJobAsync("office", 410));
    }

    [Fact]
    public async Task IncompleteImpressionPairFallsBackToSheets()
    {
        using var server = new FakeCupsServer(jobState: 5);
        var job = await Adapter(server).GetJobAsync("office", 406);

        Assert.NotNull(job);
        Assert.Equal(5, job!.TotalPages);
        Assert.Equal(3, job.PagesPrinted);
    }

    [Fact]
    public async Task JobStateReasonsJoinsEveryKeyword()
    {
        using var server = new FakeCupsServer(jobState: 5);
        var job = await Adapter(server).GetJobAsync("office", 407);

        Assert.NotNull(job);
        Assert.Equal("job-printing, none", job!.StateReasons);
    }

    [Fact]
    public async Task IncompleteSheetPairDoesNotReportZeroOfThree()
    {
        using var server = new FakeCupsServer(jobState: 5);
        var job = await Adapter(server).GetJobAsync("office", 408);

        Assert.NotNull(job);
        Assert.Equal(0, job!.TotalPages);
        Assert.Equal(0, job.PagesPrinted);
    }

    [Fact]
    public async Task GetJobsWithCompletedJobsUsesAll()
    {
        using var server = new FakeCupsServer(jobState: 5);

        await Adapter(server).GetJobsAsync("office", includeCompleted: true);

        var request = Assert.Single(server.Requests, r => r.Operation == (ushort)IppOperation.GetJobs);
        Assert.Equal("all", request.Message.Group(IppTag.OperationAttributes)!.GetString("which-jobs"));
    }

    [Fact]
    public async Task SheetsOnlyJobUsesSheetCounts()
    {
        using var server = new FakeCupsServer(jobState: 5);
        var job = await Adapter(server).GetJobAsync("office", 8);

        Assert.NotNull(job);
        Assert.Equal(5, job!.TotalPages);
        Assert.Equal(3, job.PagesPrinted);
    }

    [Fact]
    public async Task GetJobsSendsTheNotCompletedFilterAndMapsEveryJob()
    {
        using var server = new FakeCupsServer(jobState: 5);
        var jobs = await Adapter(server).GetJobsAsync("office");

        Assert.Equal(new[] { 7, 9 }, jobs.Select(j => j.Id));
        var request = Assert.Single(server.Requests, r => r.Operation == (ushort)IppOperation.GetJobs);
        Assert.Equal("not-completed", request.Message.Group(IppTag.OperationAttributes)!.GetString("which-jobs"));
    }

    [Fact]
    public async Task JobQueriesNameTheUserSoThatCupsShowsTheirJobNames()
    {
        using var server = new FakeCupsServer(jobState: 5);
        await Adapter(server).GetJobsAsync("office");
        await Adapter(server).GetJobAsync("office", 7);

        var queries = server.Requests.Where(r => r.Operation is (ushort)IppOperation.GetJobs or (ushort)IppOperation.GetJobAttributes).ToList();
        Assert.Equal(2, queries.Count);
        Assert.All(queries, q => Assert.Equal(Environment.UserName, q.Message.Group(IppTag.OperationAttributes)!.GetString("requesting-user-name")));
    }
}
