using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using PrintingTools.Core.Geometry;
using PrintingTools.Core;
using PrintingTools.Core.Rendering;
using PrintingTools.Windows.Interop;

namespace PrintingTools.Windows;

/// <summary>
/// Windows implementation of <see cref="IPrintAdapter"/> using Win32/XPS interop rather than System.Printing.
/// </summary>
internal sealed class Win32PrintAdapter : IPrintAdapter, IPrintDocumentSubmitter
{
    private static readonly Vector TargetPrintDpi = new(300, 300);
    private static readonly Vector TargetPreviewDpi = new(144, 144);
    private const string DiagnosticsCategory = "Win32PrintAdapter";
    private const string XpsFormat = "application/vnd.ms-package.xps-document";

    private readonly IPrintRenderService? _renderService;

    public Win32PrintAdapter(IPrintRenderService? renderService = null) => _renderService = renderService;

    /// <summary>Where a printer that writes files, such as Microsoft Print to PDF, puts its output. For tests; real printers ignore it.</summary>
    internal string? OutputFile { get; init; }

    internal IPrintRenderService RequireRenderService() =>
        _renderService ?? throw new InvalidOperationException(
            "Printing and document export need an IPrintRenderService from the UI layer (PrintingTools.Documents for console apps and services, PrintingTools.Wpf for WPF).");

    public Task<IReadOnlyList<PrinterInfo>> GetPrintersAsync(CancellationToken cancellationToken = default)
    {
        EnsureSupported();

        IReadOnlyList<PrinterInfo> results;
        try
        {
            var printers = Win32NativeMethods.EnumeratePrinters();
            var list = new List<PrinterInfo>(printers.Count);
            foreach (var printer in printers)
            {
                cancellationToken.ThrowIfCancellationRequested();

                var attributes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    ["Driver"] = printer.DriverName,
                    ["Port"] = printer.Port
                };

                if (!string.IsNullOrWhiteSpace(printer.Location))
                {
                    attributes["Location"] = printer.Location;
                }

                if (!string.IsNullOrWhiteSpace(printer.Comment))
                {
                    attributes["Comment"] = printer.Comment;
                }

                list.Add(new PrinterInfo(
                    new PrinterId(printer.Name),
                    printer.Name,
                    isDefault: printer.IsDefault,
                    isOnline: true,
                    isLocal: !printer.IsNetwork,
                    attributes));
            }

            results = list;
        }
        catch (Win32Exception ex)
        {
            PrintDiagnostics.Report(DiagnosticsCategory, "Enumerating printers failed.", ex);
            results = Array.Empty<PrinterInfo>();
        }

        return Task.FromResult(results);
    }

    public Task<PrintCapabilities> GetCapabilitiesAsync(PrinterId printerId, PrintTicketModel? baseTicket = null, CancellationToken cancellationToken = default)
    {
        EnsureSupported();
        cancellationToken.ThrowIfCancellationRequested();

        PrintCapabilities capabilities;
        if (!TryBuildCapabilities(printerId, out capabilities))
        {
            capabilities = PrintCapabilities.CreateDefault();
        }

        return Task.FromResult(capabilities);
    }

    public async Task<PrintSession> CreateSessionAsync(PrintRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        EnsureSupported();
        cancellationToken.ThrowIfCancellationRequested();

        var options = request.Options?.Clone() ?? new PrintOptions();
        var ticket = (request.Ticket ?? PrintTicketModel.CreateDefault()).Clone();

        var session = new PrintSession(request.Document, options, request.Description, ticket: ticket);

        try
        {
            var printers = await GetPrintersAsync(cancellationToken).ConfigureAwait(false);
            PrinterInfo? selected = null;

            if (request.PreferredPrinterId is { } preferredId)
            {
                foreach (var printer in printers)
                {
                    if (printer.Id == preferredId)
                    {
                        selected = printer;
                        break;
                    }
                }
            }

            // The job goes to this name, so the session must not show another printer or its capabilities.
            if (selected is null && !string.IsNullOrWhiteSpace(options.PrinterName))
            {
                selected = FindPrinter(printers, options.PrinterName);
            }

            selected ??= printers.Count > 0
                ? FindDefaultPrinter(printers)
                : null;

            if (selected is not null)
            {
                session.AssignPrinter(selected);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            PrintDiagnostics.Report(DiagnosticsCategory, "Failed to select default printer during session creation.", ex);
        }

        return session;
    }

    public Task<PrintPreviewModel> CreatePreviewAsync(PrintSession session, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(session);
        EnsureSupported();

        // Previews always draw bitmaps, so a render service is mandatory here (fail with the documented
        // InvalidOperationException rather than a null-argument error from deeper in the pipeline).
        var renderService = RequireRenderService();
        var includeVector = session.Options.UseVectorRenderer;
        var preview = PrintPreviewModel.Create(
            session,
            TargetPreviewDpi,
            includeBitmaps: true,
            includeVectorDocument: includeVector,
            renderService: renderService,
            cancellationToken: cancellationToken);

        return Task.FromResult(preview);
    }

    public async Task PrintAsync(PrintSession session, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(session);
        EnsureSupported();

        if (session.Options.ShowPrintDialog)
        {
            var dialogResult = await ShowPrintDialogAsync(session, cancellationToken).ConfigureAwait(false);
            if (!dialogResult)
            {
                PrintDiagnostics.Report(DiagnosticsCategory, "Print dialog cancelled or failed.", context: new { session.Description });
                return;
            }
            session.Options.ShowPrintDialog = false;
        }

        var pages = PrintRenderPipeline.CollectPages(session, TargetPrintDpi, cancellationToken);
        if (pages.Count == 0)
        {
            PrintDiagnostics.Report(DiagnosticsCategory, "Print session contained no pages.", context: new { session.Description });
            return;
        }

        var options = session.Options;
        var jobName = session.Description ?? options.JobName ?? "Print Job";

        if (!string.IsNullOrWhiteSpace(options.PdfOutputPath))
        {
            ExportDocumentFile(RequireRenderService(), pages, options.PdfOutputPath, cancellationToken);

            if (!options.ShowPrintDialog)
            {
                return;
            }
        }

        var printerName = options.PrinterName ?? session.Printer?.Name;
        if (string.IsNullOrWhiteSpace(printerName))
        {
            PrintDiagnostics.Report(DiagnosticsCategory, "Printer name is not set; skipping native submission.", context: new { session.Description });
            return;
        }

        var xpsRenderService = RequireRenderService();
        PrintRenderPipeline.EnsureRenderable(pages, xpsRenderService);
        var xpsBytes = xpsRenderService.CreateXps(pages, cancellationToken);
        if (xpsBytes.Length == 0)
        {
            PrintDiagnostics.Report(DiagnosticsCategory, "Generated XPS payload is empty; aborting print.", context: new { session.Description });
            return;
        }

        uint jobId;
        try
        {
            jobId = await SubmitXpsAsync(printerName, jobName, xpsBytes, session.Ticket, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is COMException or Win32Exception or DllNotFoundException or EntryPointNotFoundException)
        {
            PrintDiagnostics.Report(
                DiagnosticsCategory,
                "Submitting XPS spool job failed.",
                ex,
                new { Printer = printerName, session.Description });
            session.NotifyJobEvent(PrintJobEventKind.Failed, $"Failed to submit print job '{jobName}' to '{printerName}': {ex.Message}", ex);
            return;
        }

        if (jobId > 0)
        {
            session.NotifyJobEvent(PrintJobEventKind.Started, $"Spooling job '{jobName}' to '{printerName}' (Job {jobId}).");
            // On its own thread, because it waits for the spooler and PrintAsync returns when the job has been submitted.
            _ = Task.Run(() => MonitorJobAsync(session, printerName, jobId, cancellationToken), CancellationToken.None);
        }
    }

    /// <summary>
    /// Writes the pages to <paramref name="outputPath"/> as XPS (<c>.xps</c>) or PDF (anything else), creating the
    /// output directory when needed.
    /// </summary>
    /// <exception cref="InvalidOperationException">The render service produced an empty document.</exception>
    internal static string ExportDocumentFile(
        IPrintRenderService renderService,
        IReadOnlyList<PrintPage> pages,
        string outputPath,
        CancellationToken cancellationToken)
    {
        PrintRenderPipeline.EnsureRenderable(pages, renderService);

        var path = Path.GetFullPath(outputPath);
        var isXps = Path.GetExtension(path).Equals(".xps", StringComparison.OrdinalIgnoreCase);
        var document = isXps ? renderService.CreateXps(pages, cancellationToken) : renderService.CreatePdf(pages, cancellationToken);
        if (document.Length == 0)
        {
            throw new InvalidOperationException(
                $"The print render service produced an empty {(isXps ? "XPS" : "PDF")} document for '{path}'.");
        }

        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        File.WriteAllBytes(path, document);
        return path;
    }

    /// <summary>Finds a printer by name. Windows also opens printers that it does not list, such as <c>\\server\printer</c>.</summary>
    internal static PrinterInfo FindPrinter(IReadOnlyList<PrinterInfo> printers, string name) =>
        printers.FirstOrDefault(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase)) ?? new PrinterInfo(new PrinterId(name), name);

    private static PrinterInfo? FindDefaultPrinter(IReadOnlyList<PrinterInfo> printers)
    {
        foreach (var printer in printers)
        {
            if (printer.IsDefault)
            {
                return printer;
            }
        }

        return printers.Count > 0 ? printers[0] : null;
    }

    private static void EnsureSupported()
    {
        if (!OperatingSystem.IsWindows())
        {
            throw Unsupported();
        }
    }

    private static PlatformNotSupportedException Unsupported() => new("The Windows print adapter can only be used on Windows.");

    private async Task<bool> ShowPrintDialogAsync(PrintSession session, CancellationToken cancellationToken)
    {
        try
        {
            var printers = await GetPrintersAsync(cancellationToken).ConfigureAwait(false);
            var currentPrinterName = session.Options.PrinterName ?? session.Printer?.Name;

            PrinterInfo? printerInfo = null;
            if (!string.IsNullOrWhiteSpace(currentPrinterName))
            {
                foreach (var printer in printers)
                {
                    if (string.Equals(printer.Name, currentPrinterName, StringComparison.OrdinalIgnoreCase))
                    {
                        printerInfo = printer;
                        break;
                    }
                }
            }

            printerInfo ??= FindDefaultPrinter(printers) ?? printers.FirstOrDefault();

            if (printerInfo is null)
            {
                PrintDiagnostics.Report(DiagnosticsCategory, "ShowPrintDialog: no printers available.");
                return false;
            }

            if (!Win32NativeMethods.OpenPrinter(printerInfo.Name, out var printerHandle, IntPtr.Zero))
            {
                PrintDiagnostics.Report(
                    DiagnosticsCategory,
                    "ShowPrintDialog: OpenPrinter failed.",
                    context: new { Printer = printerInfo.Name, Error = Win32NativeMethods.GetLastErrorMessage() });
                return false;
            }

            using var printerHandleWrapper = new PrinterHandle(printerHandle);

            if (!TryGetDevMode(printerHandleWrapper.DangerousGetHandle(), printerInfo.Name, out var devMode))
            {
                PrintDiagnostics.Report(
                    DiagnosticsCategory,
                    "ShowPrintDialog: Unable to retrieve DEVMODE.",
                    context: new { Printer = printerInfo.Name });
                return false;
            }

            ApplyTicketToDevMode(session.Ticket, ref devMode);
            return TryShowPrintDialogCore(session, printers, printerInfo, devMode, printerHandleWrapper.DangerousGetHandle());
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            PrintDiagnostics.Report(DiagnosticsCategory, "ShowPrintDialog threw an exception.", ex);
            return false;
        }
    }

    private bool TryShowPrintDialogCore(
        PrintSession session,
        IReadOnlyList<PrinterInfo> printers,
        PrinterInfo selectedPrinter,
        Win32NativeMethods.DEVMODE devMode,
        IntPtr printerHandle)
    {
        IntPtr hDevMode = IntPtr.Zero;
        IntPtr hDevNames = IntPtr.Zero;
        IntPtr pageRangesPtr = IntPtr.Zero;

        try
        {
            var devModeSize = Marshal.SizeOf<Win32NativeMethods.DEVMODE>();
            hDevMode = Win32NativeMethods.GlobalAlloc(Win32NativeMethods.GMEM_MOVEABLE | Win32NativeMethods.GMEM_ZEROINIT, (nuint)devModeSize);
            if (hDevMode == IntPtr.Zero)
            {
                PrintDiagnostics.Report(DiagnosticsCategory, "ShowPrintDialog: GlobalAlloc for DEVMODE failed.");
                return false;
            }

            var devModePtr = Win32NativeMethods.GlobalLock(hDevMode);
            Marshal.StructureToPtr(devMode, devModePtr, false);
            Win32NativeMethods.GlobalUnlock(hDevMode);

            hDevNames = CreateDevNamesHandle(selectedPrinter);
            if (hDevNames == IntPtr.Zero)
            {
                PrintDiagnostics.Report(DiagnosticsCategory, "ShowPrintDialog: failed to allocate DEVNAMES.");
                return false;
            }

            uint flags = Win32NativeMethods.PD_USEDEVMODECOPIESANDCOLLATE | Win32NativeMethods.PD_ALLPAGES;
            var pageRangeCount = 0u;
            // The dialog also needs the buffer without a range, because the user can enter one.
            pageRangesPtr = Marshal.AllocHGlobal(Marshal.SizeOf<Win32NativeMethods.PRINTPAGERANGE>());
            if (session.Options.PageRange is { } range)
            {
                var pr = new Win32NativeMethods.PRINTPAGERANGE
                {
                    nFromPage = (uint)Math.Max(range.StartPage, 1),
                    nToPage = (uint)Math.Max(range.EndPage, range.StartPage)
                };
                Marshal.StructureToPtr(pr, pageRangesPtr, false);
                pageRangeCount = 1;
                flags |= Win32NativeMethods.PD_PAGENUMS;
            }

            var owner = Win32NativeMethods.GetForegroundWindow();
            if (owner == IntPtr.Zero)
            {
                owner = Win32NativeMethods.GetDesktopWindow();
            }

            var dialog = new Win32NativeMethods.PRINTDLGEX
            {
                lStructSize = (uint)Marshal.SizeOf<Win32NativeMethods.PRINTDLGEX>(),
                hwndOwner = owner, // required
                hDevMode = hDevMode,
                hDevNames = hDevNames,
                Flags = flags,
                nMinPage = 1,
                nMaxPage = 9999,
                nCopies = (uint)Math.Clamp(devMode.dmCopies > 0 ? devMode.dmCopies : 1, 1, 999),
                nPageRanges = pageRangeCount,
                nMaxPageRanges = 1,
                lpPageRanges = pageRangesPtr,
                nStartPage = Win32NativeMethods.START_PAGE_GENERAL,
                dwResultAction = Win32NativeMethods.PD_RESULT_CANCEL
            };

            var hr = Win32NativeMethods.PrintDlgEx(ref dialog);
            if (hr != 0)
            {
                PrintDiagnostics.Report(
                    DiagnosticsCategory,
                    "ShowPrintDialog: PrintDlgEx failed.",
                    context: new { HRESULT = hr, Printer = selectedPrinter.Name });
                return false;
            }

            if (dialog.dwResultAction != Win32NativeMethods.PD_RESULT_PRINT)
            {
                return false; // user cancelled
            }

            var updatedDevModePtr = Win32NativeMethods.GlobalLock(dialog.hDevMode);
            var updatedDevMode = Marshal.PtrToStructure<Win32NativeMethods.DEVMODE>(updatedDevModePtr);
            Win32NativeMethods.GlobalUnlock(dialog.hDevMode);

            ApplyDevModeToSession(session, updatedDevMode);

            var printerName = ReadDeviceName(dialog.hDevNames) ?? selectedPrinter.Name;
            session.Options.PrinterName = printerName;
            UpdateSessionPrinter(session, printers, printerName);

            if ((dialog.Flags & Win32NativeMethods.PD_PAGENUMS) != 0 && dialog.nPageRanges > 0 && dialog.lpPageRanges != IntPtr.Zero)
            {
                var pageRange = Marshal.PtrToStructure<Win32NativeMethods.PRINTPAGERANGE>(dialog.lpPageRanges);
                var start = (int)Math.Max(pageRange.nFromPage, 1);
                var end = (int)Math.Max(pageRange.nToPage, start);
                session.Options.PageRange = new PrintPageRange(start, end);
            }
            else if ((dialog.Flags & Win32NativeMethods.PD_PAGENUMS) == 0)
            {
                session.Options.PageRange = null;
            }

            return true;
        }
        finally
        {
            if (pageRangesPtr != IntPtr.Zero)
            {
                Marshal.FreeHGlobal(pageRangesPtr);
            }

            if (hDevMode != IntPtr.Zero)
            {
                Win32NativeMethods.GlobalFree(hDevMode);
            }

            if (hDevNames != IntPtr.Zero)
            {
                Win32NativeMethods.GlobalFree(hDevNames);
            }
        }
    }

    /// <summary>Shows the settings the app asked for in the dialog, instead of the printer's own.</summary>
    internal static void ApplyTicketToDevMode(PrintTicketModel ticket, ref Win32NativeMethods.DEVMODE devMode)
    {
        devMode.dmFields |= Win32NativeMethods.DM_ORIENTATION | Win32NativeMethods.DM_COPIES | Win32NativeMethods.DM_DUPLEX;
        devMode.dmOrientation = ticket.Orientation == PageOrientation.Landscape ? Win32NativeMethods.DMORIENT_LANDSCAPE : Win32NativeMethods.DMORIENT_PORTRAIT;
        devMode.dmCopies = (short)Math.Clamp(ticket.Copies, 1, 999);
        devMode.dmDuplex = ticket.Duplex switch
        {
            DuplexingMode.TwoSidedLongEdge => Win32NativeMethods.DMDUP_VERTICAL,
            DuplexingMode.TwoSidedShortEdge => Win32NativeMethods.DMDUP_HORIZONTAL,
            _ => Win32NativeMethods.DMDUP_SIMPLEX,
        };
        if (ticket.ColorMode != ColorMode.Auto)
        {
            devMode.dmFields |= Win32NativeMethods.DM_COLOR;
            devMode.dmColor = ticket.ColorMode == ColorMode.Color ? Win32NativeMethods.DMCOLOR_COLOR : Win32NativeMethods.DMCOLOR_MONOCHROME;
        }
    }

    /// <summary>
    /// Takes copies, duplex and colour from the dialog. The paper and the orientation stay as the document has them, because its
    /// pages are already laid out for them.
    /// </summary>
    internal static void ApplyDevModeToSession(PrintSession session, Win32NativeMethods.DEVMODE devMode)
    {
        var ticket = session.Ticket.Clone();

        if ((devMode.dmFields & Win32NativeMethods.DM_DUPLEX) != 0)
        {
            ticket.Duplex = devMode.dmDuplex switch
            {
                Win32NativeMethods.DMDUP_VERTICAL => DuplexingMode.TwoSidedLongEdge,
                Win32NativeMethods.DMDUP_HORIZONTAL => DuplexingMode.TwoSidedShortEdge,
                _ => DuplexingMode.OneSided
            };
        }
        else
        {
            ticket.Duplex = DuplexingMode.OneSided;
        }

        if ((devMode.dmFields & Win32NativeMethods.DM_COLOR) != 0)
        {
            ticket.ColorMode = devMode.dmColor == Win32NativeMethods.DMCOLOR_COLOR
                ? ColorMode.Color
                : ColorMode.Monochrome;
        }
        else
        {
            ticket.ColorMode = ColorMode.Auto;
        }

        if ((devMode.dmFields & Win32NativeMethods.DM_COPIES) != 0 && devMode.dmCopies > 0)
        {
            ticket.Copies = Math.Clamp((int)devMode.dmCopies, 1, 999);
        }

        session.UpdateTicket(ticket, adoptWarnings: false);
    }

    private void UpdateSessionPrinter(PrintSession session, IReadOnlyList<PrinterInfo> printers, string printerName)
    {
        PrinterInfo? match = null;
        foreach (var printer in printers)
        {
            if (string.Equals(printer.Name, printerName, StringComparison.OrdinalIgnoreCase))
            {
                match = printer;
                break;
            }
        }

        session.AssignPrinter(match ?? new PrinterInfo(new PrinterId(printerName), printerName));
    }

    private static IntPtr CreateDevNamesHandle(PrinterInfo printer)
    {
        var driverName = printer.Attributes.TryGetValue("Driver", out var driver) ? driver : "winspool";
        var deviceName = printer.Name;
        var outputName = printer.Attributes.TryGetValue("Port", out var port) ? port : "PORT:";

        var structSize = Marshal.SizeOf<Win32NativeMethods.DEVNAMES>();
        var totalChars = driverName.Length + deviceName.Length + outputName.Length + 3;
        var handle = Win32NativeMethods.GlobalAlloc(Win32NativeMethods.GMEM_MOVEABLE | Win32NativeMethods.GMEM_ZEROINIT, (nuint)(structSize + totalChars * sizeof(char)));
        if (handle == IntPtr.Zero)
        {
            return IntPtr.Zero;
        }

        var ptr = Win32NativeMethods.GlobalLock(handle);
        var devNames = new Win32NativeMethods.DEVNAMES
        {
            wDriverOffset = (ushort)(structSize / sizeof(char)),
            wDeviceOffset = (ushort)(structSize / sizeof(char) + driverName.Length + 1),
            wOutputOffset = (ushort)(structSize / sizeof(char) + driverName.Length + deviceName.Length + 2),
            wDefault = 0
        };

        Marshal.StructureToPtr(devNames, ptr, false);
        WriteUnicodeString(IntPtr.Add(ptr, devNames.wDriverOffset * sizeof(char)), driverName);
        WriteUnicodeString(IntPtr.Add(ptr, devNames.wDeviceOffset * sizeof(char)), deviceName);
        WriteUnicodeString(IntPtr.Add(ptr, devNames.wOutputOffset * sizeof(char)), outputName);
        Win32NativeMethods.GlobalUnlock(handle);
        return handle;
    }

    private static string? ReadDeviceName(IntPtr hDevNames)
    {
        if (hDevNames == IntPtr.Zero)
        {
            return null;
        }

        var locked = Win32NativeMethods.GlobalLock(hDevNames);
        if (locked == IntPtr.Zero)
        {
            locked = hDevNames;
        }

        try
        {
            var devNames = Marshal.PtrToStructure<Win32NativeMethods.DEVNAMES>(locked);
            return Marshal.PtrToStringUni(IntPtr.Add(locked, devNames.wDeviceOffset * sizeof(char)));
        }
        finally
        {
            if (locked != hDevNames)
            {
                Win32NativeMethods.GlobalUnlock(hDevNames);
            }
        }
    }

    private static void WriteUnicodeString(IntPtr destination, string value)
    {
        var bytes = Encoding.Unicode.GetBytes(value + "\0");
        Marshal.Copy(bytes, 0, destination, bytes.Length);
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

        if (!string.Equals(documentFormat, XpsFormat, StringComparison.OrdinalIgnoreCase))
        {
            // Windows queues take what their driver understands. Windows converts XPS for every driver, but not PDF.
            throw new NotSupportedException($"This adapter sends {XpsFormat} only, not '{documentFormat}'.");
        }

        if (!OperatingSystem.IsWindows())
        {
            throw Unsupported();
        }

        var name = string.IsNullOrWhiteSpace(jobName) ? "Print Job" : jobName;
        var effective = ticket?.MergeWithCapabilities(await GetCapabilitiesAsync(printerId, ticket, cancellationToken).ConfigureAwait(false));
        var jobId = await SubmitXpsAsync(printerId.Value, name, document, effective, cancellationToken).ConfigureAwait(false);
        return new SubmittedDocument((int)jobId, effective?.Warnings ?? Array.Empty<CapabilityWarning>());
    }

    private async Task<uint> SubmitXpsAsync(string printerName, string documentName, byte[] xps, PrintTicketModel? ticket, CancellationToken cancellationToken)
    {
        if (!OperatingSystem.IsWindows())
        {
            throw Unsupported();
        }

        // N-up, booklet and poster sheets are already arranged, so the driver must not be asked for them again.
        var printTicket = ticket is null ? null : PrintTicketXml.Create(ticket);
        var jobId = await XpsPrintJob.SubmitAsync(printerName, documentName, xps, printTicket, OutputFile, cancellationToken).ConfigureAwait(false);
        PrintDiagnostics.Report(
            DiagnosticsCategory,
            "Submitted XPS payload via the XPS Print API.",
            context: new { Printer = printerName, Bytes = xps.Length, JobId = jobId });
        return jobId;
    }

    private static async Task MonitorJobAsync(PrintSession session, string printerName, uint jobId, CancellationToken cancellationToken)
    {
        try
        {
            if (!Win32NativeMethods.OpenPrinter(printerName, out var handle, IntPtr.Zero))
            {
                PrintDiagnostics.Report(
                    DiagnosticsCategory,
                    "Monitor: OpenPrinter failed.",
                    context: new { Printer = printerName, JobId = jobId, Error = Win32NativeMethods.GetLastErrorMessage() });
                session.NotifyJobEvent(PrintJobEventKind.Failed, $"Unable to monitor job {jobId} on '{printerName}': OpenPrinter failed.");
                return;
            }

            using var printer = new PrinterHandle(handle);
            IntPtr buffer = IntPtr.Zero;
            IntPtr changeHandle = IntPtr.Zero;

            try
            {
                if (!TryGetJob(printer.DangerousGetHandle(), jobId, ref buffer, out var initialInfo))
                {
                    ReportLostJob(session, printerName, jobId, Marshal.GetLastPInvokeError(), lastStatus: 0);
                    return;
                }

                var lastStatus = initialInfo.Status;
                LogJobStatus(session, printerName, jobId, initialInfo);
                if (IsJobComplete(initialInfo.Status) || IsJobError(initialInfo.Status))
                {
                    if (IsJobComplete(initialInfo.Status))
                    {
                        session.NotifyJobEvent(PrintJobEventKind.Completed, $"Job {jobId} on '{printerName}' completed.");
                    }
                    else if (IsJobError(initialInfo.Status))
                    {
                        session.NotifyJobEvent(PrintJobEventKind.Failed, $"Job {jobId} on '{printerName}' reported error state: {DescribeJobStatus(initialInfo.Status)}");
                    }
                    return;
                }

                changeHandle = Win32NativeMethods.FindFirstPrinterChangeNotification(printer.DangerousGetHandle(), Win32NativeMethods.PRINTER_CHANGE_JOB, 0, IntPtr.Zero);
                var notificationsEnabled = changeHandle != IntPtr.Zero && changeHandle.ToInt64() != -1;
                if (notificationsEnabled)
                {
                    PrintDiagnostics.Report(
                        DiagnosticsCategory,
                        "Monitor: using printer change notifications.",
                        context: new { Printer = printerName, JobId = jobId });
                    session.NotifyJobEvent(PrintJobEventKind.Unknown, $"Monitoring job {jobId} on '{printerName}'.");
                }

                var stopwatch = Stopwatch.StartNew();
                const int pollIntervalMs = 1000;
                const int maxDurationMs = 60000;

                while (!cancellationToken.IsCancellationRequested && stopwatch.ElapsedMilliseconds <= maxDurationMs)
                {
                    if (notificationsEnabled)
                    {
                        var waitResult = Win32NativeMethods.WaitForSingleObject(changeHandle, (uint)pollIntervalMs);
                        if (waitResult == Win32NativeMethods.WAIT_OBJECT_0)
                        {
                            if (!Win32NativeMethods.FindNextPrinterChangeNotification(changeHandle, out var change, IntPtr.Zero, IntPtr.Zero))
                            {
                                notificationsEnabled = false;
                            }
                            else if ((change & Win32NativeMethods.PRINTER_CHANGE_JOB) == 0)
                            {
                                continue;
                            }
                        }
                        else if (waitResult != Win32NativeMethods.WAIT_TIMEOUT)
                        {
                            notificationsEnabled = false;
                        }
                    }
                    else
                    {
                        await Task.Delay(pollIntervalMs, cancellationToken).ConfigureAwait(false);
                    }

                    if (!TryGetJob(printer.DangerousGetHandle(), jobId, ref buffer, out var info))
                    {
                        ReportLostJob(session, printerName, jobId, Marshal.GetLastPInvokeError(), lastStatus);
                        return;
                    }

                    lastStatus = info.Status;
                    LogJobStatus(session, printerName, jobId, info);

                    if (IsJobComplete(info.Status))
                    {
                        PrintDiagnostics.Report(
                            DiagnosticsCategory,
                            "Monitor: job completed.",
                            context: new { Printer = printerName, JobId = jobId });
                        session.NotifyJobEvent(PrintJobEventKind.Completed, $"Job {jobId} on '{printerName}' completed.");
                        return;
                    }

                    if (IsJobError(info.Status))
                    {
                        PrintDiagnostics.Report(
                            DiagnosticsCategory,
                            "Monitor: job error detected.",
                            context: new { Printer = printerName, JobId = jobId, StatusFlags = info.Status });
                        session.NotifyJobEvent(PrintJobEventKind.Failed, $"Job {jobId} on '{printerName}' reported error state: {DescribeJobStatus(info.Status)}");
                        return;
                    }
                }

                session.NotifyJobEvent(PrintJobEventKind.Unknown, $"Stopped monitoring job {jobId} on '{printerName}'.");
            }
            finally
            {
                if (changeHandle != IntPtr.Zero && changeHandle.ToInt64() != -1)
                {
                    Win32NativeMethods.FindClosePrinterChangeNotification(changeHandle);
                }

                if (buffer != IntPtr.Zero)
                {
                    Marshal.FreeHGlobal(buffer);
                }
            }
        }
        catch (OperationCanceledException)
        {
            PrintDiagnostics.Report(
                DiagnosticsCategory,
                "Monitor: cancelled.",
                context: new { Printer = printerName, JobId = jobId });
            session.NotifyJobEvent(PrintJobEventKind.Cancelled, $"Monitoring cancelled for job {jobId} on '{printerName}'.");
        }
        catch (Exception ex)
        {
            PrintDiagnostics.Report(
                DiagnosticsCategory,
                "Monitor: exception raised.",
                ex,
                new { Printer = printerName, JobId = jobId });
            session.NotifyJobEvent(PrintJobEventKind.Failed, $"Exception while monitoring job {jobId} on '{printerName}': {ex.Message}");
        }
    }

    /// <summary>The spooler forgets a job when it has been printed or deleted, so a missing job is the usual end.</summary>
    internal static void ReportLostJob(PrintSession session, string printerName, uint jobId, int error, uint lastStatus)
    {
        const int invalidParameter = 87; // what GetJob reports for a job that does not exist
        if (error != invalidParameter)
        {
            PrintDiagnostics.Report(DiagnosticsCategory, "Monitor: GetJob failed.", context: new { Printer = printerName, JobId = jobId, Error = error });
            session.NotifyJobEvent(PrintJobEventKind.Unknown, $"Unable to query job {jobId} on '{printerName}'.");
        }
        else if ((lastStatus & (JobStatusDeleting | JobStatusDeleted)) != 0)
        {
            session.NotifyJobEvent(PrintJobEventKind.Cancelled, $"Job {jobId} on '{printerName}' was deleted.");
        }
        else
        {
            session.NotifyJobEvent(PrintJobEventKind.Completed, $"Job {jobId} on '{printerName}' left the queue.");
        }
    }

    private static void LogJobStatus(PrintSession session, string printerName, uint jobId, Win32NativeMethods.JOB_INFO_2 info)
    {
        var statusDescription = DescribeJobStatus(info.Status);

        PrintDiagnostics.Report(
            DiagnosticsCategory,
            "Monitor: job status update.",
            context: new
            {
                Printer = printerName,
                JobId = jobId,
                StatusFlags = info.Status,
                info.PagesPrinted,
                info.TotalPages
            });

        var message = $"Job {jobId} on '{printerName}' status: {statusDescription} ({info.PagesPrinted}/{info.TotalPages}).";
        session.NotifyJobEvent(PrintJobEventKind.Unknown, message);
    }

    private static string DescribeJobStatus(uint status)
    {
        if (status == 0)
        {
            return "Pending";
        }

        var states = new List<string>();

        if ((status & JobStatusPrinted) != 0)
        {
            states.Add("Printed");
        }
        if ((status & JobStatusComplete) != 0)
        {
            states.Add("Complete");
        }
        if ((status & JobStatusError) != 0)
        {
            states.Add("Error");
        }
        if ((status & JobStatusBlocked) != 0)
        {
            states.Add("Blocked");
        }
        if ((status & JobStatusUserIntervention) != 0)
        {
            states.Add("Needs Attention");
        }

        return states.Count > 0 ? string.Join(", ", states) : $"0x{status:X}";
    }

    private static bool TryGetJob(IntPtr printerHandle, uint jobId, ref IntPtr buffer, out Win32NativeMethods.JOB_INFO_2 info)
    {
        info = default;
        const uint level = 2;

        if (buffer == IntPtr.Zero)
        {
            if (!Win32NativeMethods.GetJob(printerHandle, jobId, level, IntPtr.Zero, 0, out var bytesNeeded) && Marshal.GetLastWin32Error() != 122)
            {
                return false;
            }

            if (bytesNeeded == 0)
            {
                return false;
            }

            buffer = Marshal.AllocHGlobal((nint)bytesNeeded);
        }

        if (!Win32NativeMethods.GetJob(printerHandle, jobId, level, buffer, (uint)Marshal.SizeOf<Win32NativeMethods.JOB_INFO_2>(), out var required))
        {
            var error = Marshal.GetLastWin32Error();
            if (error != 122)
            {
                return false;
            }

            Marshal.FreeHGlobal(buffer);
            buffer = Marshal.AllocHGlobal((nint)required);
            if (!Win32NativeMethods.GetJob(printerHandle, jobId, level, buffer, required, out _))
            {
                return false;
            }
        }

        info = Marshal.PtrToStructure<Win32NativeMethods.JOB_INFO_2>(buffer);
        return true;
    }

    private static bool IsJobComplete(uint status) => (status & (JobStatusPrinted | JobStatusComplete)) != 0;

    private static bool IsJobError(uint status) => (status & (JobStatusError | JobStatusBlocked | JobStatusUserIntervention)) != 0;

    private const uint JobStatusError = 0x00000002;
    private const uint JobStatusDeleting = 0x00000004;
    private const uint JobStatusDeleted = 0x00000100;
    private const uint JobStatusPrinted = 0x00000080;
    private const uint JobStatusComplete = 0x00001000;
    private const uint JobStatusBlocked = 0x00000200;
    private const uint JobStatusUserIntervention = 0x00000400;

    private static bool TryBuildCapabilities(PrinterId printerId, out PrintCapabilities capabilities)
    {
        capabilities = PrintCapabilities.CreateDefault();

        try
        {
            if (!Win32NativeMethods.OpenPrinter(printerId.Value, out var handle, IntPtr.Zero))
            {
                PrintDiagnostics.Report(
                    DiagnosticsCategory,
                    "OpenPrinter for capabilities failed.",
                    context: new { Printer = printerId.Value, Error = Win32NativeMethods.GetLastErrorMessage() });
                return false;
            }

            using var printer = new PrinterHandle(handle);
            if (!TryGetDevMode(printer.DangerousGetHandle(), printerId.Value, out var devMode))
            {
                return false;
            }

            capabilities = DeviceCapabilityReader.Read(printerId.Value, devMode);
            return true;
        }
        catch (Exception ex)
        {
            PrintDiagnostics.Report(
                DiagnosticsCategory,
                "Building capabilities failed.",
                ex,
                new { Printer = printerId.Value });
            return false;
        }
    }

    private static bool TryGetDevMode(IntPtr printerHandle, string printerName, out Win32NativeMethods.DEVMODE devMode)
    {
        devMode = default;

        int size = Win32NativeMethods.DocumentProperties(IntPtr.Zero, printerHandle, printerName, IntPtr.Zero, IntPtr.Zero, 0);
        if (size <= 0)
        {
            return false;
        }

        var buffer = Marshal.AllocHGlobal(size);
        try
        {
            int result = Win32NativeMethods.DocumentProperties(IntPtr.Zero, printerHandle, printerName, buffer, IntPtr.Zero, Win32NativeMethods.DM_OUT_BUFFER);
            if (result < 0)
            {
                return false;
            }

            devMode = Marshal.PtrToStructure<Win32NativeMethods.DEVMODE>(buffer);
            return true;
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }
}
