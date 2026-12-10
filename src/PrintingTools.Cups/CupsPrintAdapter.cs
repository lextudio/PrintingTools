using PrintingTools.Core;
using PrintingTools.Core.Rendering;
using PrintingTools.Cups.Ipp;

namespace PrintingTools.Cups;

/// <summary>
/// <see cref="IPrintAdapter"/> for Linux and macOS that talks IPP to the local CUPS server. Queues and capabilities
/// are read with <c>CUPS-Get-Printers</c> / <c>Get-Printer-Attributes</c>; jobs are submitted as PDF with
/// <c>Validate-Job</c> + <c>Print-Job</c> and followed with <c>Get-Job-Attributes</c>. Rendering comes from the
/// UI layer through <see cref="IPrintRenderService"/>.
/// </summary>
public sealed class CupsPrintAdapter : IPrintAdapter, IPrintDocumentSubmitter, IPrintJobAdapter
{
    private const string DiagnosticsCategory = "CupsPrintAdapter";
    private static readonly Core.Geometry.Vector TargetPrintDpi = new(300, 300);
    private static readonly Core.Geometry.Vector TargetPreviewDpi = new(144, 144);
    private static readonly string[] JobAttributes =
    {
        "job-id", "job-name", "job-state", "job-state-reasons", "job-originating-user-name",
        "job-media-sheets-completed", "job-impressions-completed", "job-impressions", "job-media-sheets",
        "job-printer-queue-position", "time-at-creation",
    };

    private readonly IppClient _client;
    private readonly IPrintRenderService? _renderService;
    private readonly TimeSpan _jobPollInterval;
    private readonly TimeSpan _jobTimeout;
    private readonly Func<string?> _userDefault;

    public CupsPrintAdapter(IppClient? client = null, IPrintRenderService? renderService = null, TimeSpan? jobPollInterval = null, TimeSpan? jobTimeout = null)
        : this(client, renderService, jobPollInterval, jobTimeout, CupsUserDefaults.GetDefaultPrinter)
    {
    }

    internal CupsPrintAdapter(IppClient? client, IPrintRenderService? renderService, TimeSpan? jobPollInterval, TimeSpan? jobTimeout, Func<string?> userDefault)
    {
        _userDefault = userDefault;
        _client = client ?? new IppClient();
        _renderService = renderService;
        _jobPollInterval = jobPollInterval ?? TimeSpan.FromSeconds(2);
        _jobTimeout = jobTimeout ?? TimeSpan.FromMinutes(30);
    }

    internal IPrintRenderService RequireRenderService() =>
        _renderService ?? throw new InvalidOperationException(
            "Printing and document export need an IPrintRenderService from the UI layer (PrintingTools.Documents for console apps and services, PrintingTools.Wpf for WPF).");

    public async Task<IReadOnlyList<PrinterInfo>> GetPrintersAsync(CancellationToken cancellationToken = default)
    {
        var defaultName = await GetDefaultPrinterNameAsync(cancellationToken).ConfigureAwait(false);

        var request = _client.CreateRequest(IppOperation.CupsGetPrinters);
        AddRequestedAttributes(request, CupsAttributeMapper.PrinterListAttributes);
        var response = await _client.SendAsync(request, cancellationToken).ConfigureAwait(false);

        defaultName = ChooseDefault(response, _userDefault(), defaultName);
        var printers = new List<PrinterInfo>();
        foreach (var group in response.AllGroups(IppTag.PrinterAttributes))
        {
            try
            {
                printers.Add(CupsAttributeMapper.ToPrinterInfo(group, defaultName));
            }
            catch (FormatException ex)
            {
                PrintDiagnostics.Report(DiagnosticsCategory, "Skipped a CUPS queue with unusable attributes.", ex);
            }
        }

        return printers;
    }

    public async Task<IReadOnlyList<PrintJobInfo>> GetJobsAsync(
        PrinterId printerId, bool includeCompleted = false, CancellationToken cancellationToken = default)
    {
        var printerName = printerId.Value;
        var request = _client.CreateRequest(IppOperation.GetJobs, _client.GetPrinterUri(printerName));
        AddRequestingUser(request);
        request.Groups[0].Attributes.Add(new IppAttribute(
            "which-jobs", IppTag.Keyword, IppValue.FromString(includeCompleted ? "all" : "not-completed", IppTag.Keyword)));
        AddRequestedAttributes(request, JobAttributes);
        var response = await _client.SendToPrinterAsync(request, printerName, cancellationToken).ConfigureAwait(false);

        var jobs = new List<PrintJobInfo>();
        foreach (var group in response.AllGroups(IppTag.JobAttributes))
        {
            jobs.Add(ToJobInfo(group));
        }

        return jobs;
    }

    public async Task<PrintJobInfo?> GetJobAsync(PrinterId printerId, int jobId, CancellationToken cancellationToken = default)
    {
        var printerName = printerId.Value;
        var request = _client.CreateRequest(IppOperation.GetJobAttributes, _client.GetPrinterUri(printerName));
        request.Groups[0].Attributes.Add(new IppAttribute("job-id", IppTag.Integer, IppValue.FromInteger(jobId)));
        AddRequestingUser(request);
        AddRequestedAttributes(request, JobAttributes);
        IppMessage response;
        try
        {
            response = await _client.SendToPrinterAsync(request, printerName, cancellationToken).ConfigureAwait(false);
        }
        catch (IppException ex) when (ex.Status is 0x0406 or 0x0407)
        {
            // client-error-not-found / client-error-gone: the job was purged, which the contract reports as null.
            return null;
        }

        var group = response.Group(IppTag.JobAttributes)
                    ?? throw new IppException(0, $"CUPS returned no job attributes for job {jobId} on '{printerName}'.");
        return ToJobInfo(group);
    }

    public async Task CancelJobAsync(PrinterId printerId, int jobId, CancellationToken cancellationToken = default)
    {
        var printerName = printerId.Value;
        var request = _client.CreateRequest(IppOperation.CancelJob, _client.GetPrinterUri(printerName));
        request.Groups[0].Attributes.Add(new IppAttribute("job-id", IppTag.Integer, IppValue.FromInteger(jobId)));
        // CUPS checks that the requesting user owns the job; Print-Job set the same name.
        AddRequestingUser(request);
        // SendAsync throws IppException for a non-success status, so a refused cancel surfaces there.
        await _client.SendToPrinterAsync(request, printerName, cancellationToken).ConfigureAwait(false);
    }

    public async Task<PrintCapabilities> GetCapabilitiesAsync(PrinterId printerId, PrintTicketModel? baseTicket = null, CancellationToken cancellationToken = default)
    {
        var attributes = await GetPrinterAttributesAsync(printerId.Value, CupsAttributeMapper.CapabilityAttributes, cancellationToken).ConfigureAwait(false);
        return CupsAttributeMapper.ToCapabilities(attributes);
    }

    public async Task<PrintSession> CreateSessionAsync(PrintRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();

        var options = request.Options?.Clone() ?? new PrintOptions();
        var ticket = (request.Ticket ?? PrintTicketModel.CreateDefault()).Clone();
        var session = new PrintSession(request.Document, options, request.Description, ticket: ticket);

        try
        {
            var printers = await GetPrintersAsync(cancellationToken).ConfigureAwait(false);
            var selected = request.PreferredPrinterId is { } preferred
                ? printers.FirstOrDefault(p => p.Id == preferred)
                : FindPrinter(printers, options.PrinterName);
            selected ??= printers.FirstOrDefault(p => p.IsDefault) ?? printers.FirstOrDefault();
            if (selected is not null)
            {
                // Submission addresses the queue by options.PrinterName, so a display name becomes the queue name here.
                if (options.PrinterName is not null && FindPrinter(printers, options.PrinterName) is { } named)
                {
                    session.Options.PrinterName = named.Id.Value;
                }

                session.AssignPrinter(selected);
            }
        }
        catch (Exception ex) when (ex is IppException or HttpRequestException or TaskCanceledException && !cancellationToken.IsCancellationRequested)
        {
            // No CUPS (or it is unreachable): the session is still usable for preview and PDF export.
            PrintDiagnostics.Report(DiagnosticsCategory, "Could not reach CUPS while creating the session; continuing without a printer.", ex);
        }

        return session;
    }

    public Task<PrintPreviewModel> CreatePreviewAsync(PrintSession session, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(session);

        var renderService = RequireRenderService();
        var preview = PrintPreviewModel.Create(
            session,
            TargetPreviewDpi,
            includeBitmaps: true,
            includeVectorDocument: session.Options.UseVectorRenderer,
            renderService: renderService,
            cancellationToken: cancellationToken);

        return Task.FromResult(preview);
    }

    public async Task PrintAsync(PrintSession session, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(session);

        var options = session.Options;
        var pages = PrintRenderPipeline.CollectPages(session, TargetPrintDpi, cancellationToken);
        if (pages.Count == 0)
        {
            PrintDiagnostics.Report(DiagnosticsCategory, "Print session contained no pages.", context: new { session.Description });
            return;
        }

        var renderService = RequireRenderService();
        PrintRenderPipeline.EnsureRenderable(pages, renderService);

        var pdf = renderService.CreatePdf(pages, cancellationToken);
        if (pdf.Length == 0)
        {
            throw new InvalidOperationException("The print render service produced an empty PDF document.");
        }

        if (!string.IsNullOrWhiteSpace(options.PdfOutputPath))
        {
            var path = Path.GetFullPath(options.PdfOutputPath);
            var directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            await File.WriteAllBytesAsync(path, pdf, cancellationToken).ConfigureAwait(false);
            if (!options.ShowPrintDialog)
            {
                return;
            }
        }

        var printerName = options.PrinterName ?? session.Printer?.Id.Value;
        if (string.IsNullOrWhiteSpace(printerName))
        {
            PrintDiagnostics.Report(DiagnosticsCategory, "Printer name is not set; skipping submission.", context: new { session.Description });
            return;
        }

        var jobName = session.Description ?? options.JobName ?? "Print Job";
        IppMessage response;
        try
        {
            var attributes = await GetPrinterAttributesAsync(printerName, CupsAttributeMapper.CapabilityAttributes, cancellationToken).ConfigureAwait(false);
            if (!CupsAttributeMapper.AcceptsPdf(attributes))
            {
                throw new InvalidOperationException($"The queue '{printerName}' does not accept application/pdf, so this adapter cannot print to it.");
            }

            var capabilities = CupsAttributeMapper.ToCapabilities(attributes);
            var jobAttributes = CupsAttributeMapper.ToJobAttributes(session.Ticket.MergeWithCapabilities(capabilities), capabilities);

            var printerUri = _client.GetPrinterUri(printerName);
            await ValidateJobAsync(printerName, printerUri, jobName, jobAttributes, session.Ticket, cancellationToken).ConfigureAwait(false);

            var submit = _client.CreateRequest(IppOperation.PrintJob, printerUri);
            AddJobOperationAttributes(submit, jobName, "application/pdf");
            submit.Groups.Add(jobAttributes);
            submit.Document = pdf;
            response = await _client.SendToPrinterAsync(submit, printerName, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IppException or HttpRequestException)
        {
            session.NotifyJobEvent(PrintJobEventKind.Failed, $"Failed to submit print job '{jobName}' to '{printerName}': {ex.Message}", ex);
            throw;
        }

        var jobId = response.Group(IppTag.JobAttributes)?.GetInt32("job-id") ?? 0;
        session.NotifyJobEvent(PrintJobEventKind.Started, $"Submitted job '{jobName}' to '{printerName}' (job {jobId}).");
        if (jobId > 0)
        {
            // Detached on purpose: the caller's token governs submission only; monitoring ends on a terminal state or the job timeout.
            _ = MonitorJobAsync(session, printerName, jobId, jobName, CancellationToken.None);
        }
    }

    public async Task<SubmittedDocument> SubmitDocumentAsync(
        PrinterId printerId,
        byte[] document,
        string documentFormat,
        string jobName,
        PrintTicketModel? ticket = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentException.ThrowIfNullOrWhiteSpace(documentFormat);
        if (document.Length == 0)
        {
            throw new ArgumentException("The document is empty.", nameof(document));
        }

        if (!string.Equals(documentFormat, "application/pdf", StringComparison.OrdinalIgnoreCase))
        {
            // Queues take PDF (a real CUPS accepted application/pdf and rejected application/oxps); nothing here converts.
            throw new NotSupportedException($"This adapter sends application/pdf only, not '{documentFormat}'.");
        }

        var printerName = printerId.Value;
        var attributes = await GetPrinterAttributesAsync(printerName, CupsAttributeMapper.CapabilityAttributes, cancellationToken).ConfigureAwait(false);
        if (!CupsAttributeMapper.AcceptsPdf(attributes))
        {
            throw new InvalidOperationException($"The queue '{printerName}' does not accept application/pdf, so this adapter cannot print to it.");
        }

        var capabilities = CupsAttributeMapper.ToCapabilities(attributes);
        var requested = ticket ?? new PrintTicketModel(capabilities.GetDefaultPageMediaSize() ?? CommonPageMediaSizes.Letter)
        {
            Orientation = capabilities.GetDefaultOrientation(),
            ColorMode = capabilities.GetDefaultColorMode(),
            Copies = capabilities.GetDefaultCopies(),
        };
        var effective = requested.MergeWithCapabilities(capabilities);
        var jobAttributes = CupsAttributeMapper.ToJobAttributes(effective, capabilities);
        var printerUri = _client.GetPrinterUri(printerName);
        var name = string.IsNullOrWhiteSpace(jobName) ? "Print Job" : jobName;

        await ValidateJobAsync(printerName, printerUri, name, jobAttributes, effective, cancellationToken).ConfigureAwait(false);

        var submit = _client.CreateRequest(IppOperation.PrintJob, printerUri);
        AddJobOperationAttributes(submit, name, "application/pdf");
        submit.Groups.Add(jobAttributes);
        submit.Document = document;
        var response = await _client.SendToPrinterAsync(submit, printerName, cancellationToken).ConfigureAwait(false);
        return new SubmittedDocument(response.Group(IppTag.JobAttributes)?.GetInt32("job-id") ?? 0, effective.Warnings);
    }

    private async Task ValidateJobAsync(
        string printerName, string printerUri, string jobName, IppAttributeGroup jobAttributes, PrintTicketModel ticket, CancellationToken cancellationToken)
    {
        var validate = _client.CreateRequest(IppOperation.ValidateJob, printerUri);
        AddJobOperationAttributes(validate, jobName, "application/pdf");
        validate.Groups.Add(jobAttributes);

        var response = await _client.SendToPrinterAsync(validate, printerName, cancellationToken).ConfigureAwait(false);
        foreach (var unsupported in response.AllGroups(IppTag.UnsupportedAttributes).SelectMany(g => g.Attributes))
        {
            // CUPS substitutes or ignores these; surface them as ticket warnings rather than failing the job.
            ticket.AddWarning("IppUnsupportedAttribute", $"The queue does not support {unsupported.Name}={unsupported.First}.");
        }
    }

    private async Task MonitorJobAsync(PrintSession session, string printerName, int jobId, string jobName, CancellationToken cancellationToken)
    {
        try
        {
            var deadline = DateTime.UtcNow + _jobTimeout;
            while (!cancellationToken.IsCancellationRequested)
            {
                if (DateTime.UtcNow >= deadline)
                {
                    session.NotifyJobEvent(PrintJobEventKind.Failed, $"Gave up waiting for job '{jobName}' on '{printerName}' after {_jobTimeout.TotalMinutes:0.#} minutes.");
                    return;
                }

                await Task.Delay(_jobPollInterval, cancellationToken).ConfigureAwait(false);

                var request = _client.CreateRequest(IppOperation.GetJobAttributes, _client.GetPrinterUri(printerName));
                request.Groups[0].Attributes.Add(new IppAttribute("job-id", IppTag.Integer, IppValue.FromInteger(jobId)));
                AddRequestedAttributes(request, new[] { "job-state", "job-state-reasons", "job-state-message" });
                var response = await _client.SendToPrinterAsync(request, printerName, cancellationToken).ConfigureAwait(false);

                var state = response.Group(IppTag.JobAttributes)?.GetInt32("job-state");
                switch (state)
                {
                    case 9: // completed
                        session.NotifyJobEvent(PrintJobEventKind.Completed, $"Job '{jobName}' completed on '{printerName}'.");
                        return;
                    case 7: // canceled
                        session.NotifyJobEvent(PrintJobEventKind.Cancelled, $"Job '{jobName}' was cancelled on '{printerName}'.");
                        return;
                    case 8: // aborted
                        session.NotifyJobEvent(PrintJobEventKind.Failed, $"Job '{jobName}' was aborted on '{printerName}'.");
                        return;
                }
            }
        }
        catch (OperationCanceledException)
        {
            // The caller stopped waiting; the job itself keeps going in CUPS.
        }
        catch (Exception ex) when (ex is IppException or HttpRequestException)
        {
            session.NotifyJobEvent(PrintJobEventKind.Failed, $"Lost track of job '{jobName}' on '{printerName}': {ex.Message}", ex);
        }
    }

    /// <summary>The user's default when the server lists that queue (as <c>lp</c> resolves it), else the server's own default.</summary>
    private static string? ChooseDefault(IppMessage printers, string? userDefault, string? serverDefault) =>
        userDefault is not null && printers.AllGroups(IppTag.PrinterAttributes)
            .Any(g => string.Equals(g.GetString("printer-name"), userDefault, StringComparison.OrdinalIgnoreCase))
            ? userDefault
            : serverDefault;

    /// <summary>
    /// Maps a name given by the caller to the queue to address: printers show <c>printer-info</c> as their name, but
    /// CUPS only knows the queue name.
    /// </summary>
    private static PrinterInfo? FindPrinter(IReadOnlyList<PrinterInfo> printers, string? name) =>
        string.IsNullOrWhiteSpace(name)
            ? null
            : printers.FirstOrDefault(p => string.Equals(p.Id.Value, name, StringComparison.OrdinalIgnoreCase))
              ?? printers.FirstOrDefault(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase));

    private async Task<string?> GetDefaultPrinterNameAsync(CancellationToken cancellationToken)
    {
        try
        {
            var request = _client.CreateRequest(IppOperation.CupsGetDefault);
            AddRequestedAttributes(request, new[] { "printer-name" });
            var response = await _client.SendAsync(request, cancellationToken).ConfigureAwait(false);
            return response.Group(IppTag.PrinterAttributes)?.GetString("printer-name");
        }
        catch (IppException)
        {
            return null; // no default destination configured
        }
    }

    private async Task<IppAttributeGroup> GetPrinterAttributesAsync(string printerName, string[] requested, CancellationToken cancellationToken)
    {
        var request = _client.CreateRequest(IppOperation.GetPrinterAttributes, _client.GetPrinterUri(printerName));
        AddRequestedAttributes(request, requested);
        var response = await _client.SendToPrinterAsync(request, printerName, cancellationToken).ConfigureAwait(false);
        return response.Group(IppTag.PrinterAttributes)
               ?? throw new IppException(0, $"CUPS returned no printer attributes for '{printerName}'.");
    }

    private static void AddRequestedAttributes(IppMessage request, IEnumerable<string> names)
    {
        var values = names.Select(n => IppValue.FromString(n, IppTag.Keyword)).ToArray();
        request.Groups[0].Attributes.Add(new IppAttribute("requested-attributes", IppTag.Keyword, values));
    }

    /// <summary>
    /// Says who is asking. CUPS hides the name and owner of a job from everyone but its owner, so without this not even the
    /// user's own jobs have names.
    /// </summary>
    private static void AddRequestingUser(IppMessage request) =>
        request.Groups[0].Attributes.Add(new IppAttribute("requesting-user-name", IppTag.NameWithoutLanguage,
            IppValue.FromString(Environment.UserName, IppTag.NameWithoutLanguage)));

    private static void AddJobOperationAttributes(IppMessage request, string jobName, string documentFormat)
    {
        AddRequestingUser(request);
        request.Groups[0].Attributes.Add(new IppAttribute("job-name", IppTag.NameWithoutLanguage, IppValue.FromString(jobName, IppTag.NameWithoutLanguage)));
        request.Groups[0].Attributes.Add(new IppAttribute("document-format", IppTag.MimeMediaType, IppValue.FromString(documentFormat, IppTag.MimeMediaType)));
    }

    private static PrintJobInfo ToJobInfo(IppAttributeGroup group)
    {
        var id = group.GetInt32("job-id") ?? 0;
        var name = group.GetString("job-name") ?? $"Job {id}";
        var state = group.GetInt32("job-state") switch
        {
            3 => PrintJobState.Pending,
            4 => PrintJobState.PendingHeld,
            5 => PrintJobState.Processing,
            6 => PrintJobState.Stopped,
            7 => PrintJobState.Canceled,
            8 => PrintJobState.Aborted,
            9 => PrintJobState.Completed,
            _ => PrintJobState.Unknown,
        };

        // Impressions are pages and sheets are physical sheets, so a duplex job's two counts differ. Use one pair for both
        // values: impressions when either is reported, otherwise sheets.
        var totalImpressions = group.GetInt32("job-impressions");
        var completedImpressions = group.GetInt32("job-impressions-completed");
        var totalSheets = group.GetInt32("job-media-sheets");
        var completedSheets = group.GetInt32("job-media-sheets-completed");
        // A pair is usable only when both values are present: a lone completed count would otherwise report "0 of 7 pages"
        // (or "0 of 3 sheets"). Prefer the complete impressions pair, then the complete sheets pair, otherwise report unknown.
        var (totalPages, pagesPrinted) =
            totalImpressions is not null && completedImpressions is not null ? (totalImpressions.Value, completedImpressions.Value) :
            totalSheets is not null && completedSheets is not null ? (totalSheets.Value, completedSheets.Value) :
            (0, 0);
        var created = group.GetInt32("time-at-creation");
        var submittedAt = created is { } seconds ? DateTimeOffset.FromUnixTimeSeconds(seconds) : (DateTimeOffset?)null;
        var position = group.GetInt32("job-printer-queue-position") ?? 0;
        var reasons = group.GetStrings("job-state-reasons").ToArray();

        return new PrintJobInfo(
            id,
            name,
            state,
            group.GetString("job-originating-user-name"),
            pagesPrinted,
            totalPages,
            position,
            submittedAt,
            reasons.Length == 0 ? null : string.Join(", ", reasons));
    }
}

/// <summary>Creates the CUPS/IPP adapter on the platforms that ship CUPS (Linux and macOS).</summary>
public sealed class CupsPrintAdapterFactory
{
    private readonly IPrintRenderService? _renderService;
    private readonly IppClient? _client;

    public CupsPrintAdapterFactory(IPrintRenderService? renderService = null, IppClient? client = null)
    {
        _renderService = renderService;
        _client = client;
    }

    public bool IsSupported => OperatingSystem.IsLinux() || OperatingSystem.IsMacOS() || OperatingSystem.IsFreeBSD();

    public IPrintAdapter? CreateAdapter() =>
        IsSupported ? new CupsPrintAdapter(_client, _renderService) : null;
}
