using System.Runtime.Versioning;
using PrintingTools.Core;
using PrintingTools.Documents;
using PrintingTools.Windows.Interop;
using Xunit;

namespace PrintingTools.Windows.Tests;

public class SubmitDocumentTests
{
    private const string Xps = "application/vnd.ms-package.xps-document";

    [Fact]
    public async Task RefusesWhatItCannotSend()
    {
        IPrintDocumentSubmitter adapter = new Win32PrintAdapter();
        await Assert.ThrowsAsync<NotSupportedException>(() => adapter.SubmitDocumentAsync("any", new byte[] { 1 }, "application/pdf", "job"));
        await Assert.ThrowsAsync<ArgumentException>(() => adapter.SubmitDocumentAsync("any", Array.Empty<byte>(), Xps, "job"));
        if (!OperatingSystem.IsWindows())
        {
            await Assert.ThrowsAsync<PlatformNotSupportedException>(() => adapter.SubmitDocumentAsync("any", new byte[] { 1 }, Xps, "job"));
        }
    }

    /// <summary>
    /// Sends a console-made document through the real spooler and a driver that does not take XPS, into a file.
    /// </summary>
    [PdfPrinterFact]
    [SupportedOSPlatform("windows")]
    public async Task WindowsConvertsTheXpsForTheDriver()
    {
        var output = Path.Combine(Path.GetTempPath(), "pt-" + Guid.NewGuid().ToString("N") + ".pdf");
        try
        {
            var xps = new ReportDocument().AddHeading("Console").AddParagraph("Printed without a UI framework.").ToXps();
            using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(1));
            await XpsPrintJob.SubmitAsync(PdfPrinterFactAttribute.Printer, "PrintingTools test", xps, printTicket: null, output, timeout.Token);

            var pdf = await ReadOutputAsync(output, timeout.Token);
            Assert.True(pdf.AsSpan().StartsWith("%PDF-"u8), "The driver did not write a PDF file.");
        }
        finally
        {
            File.Delete(output);
        }
    }

    /// <summary>
    /// Prints through the manager like an app does: the real driver reports its capabilities, the settings reach it as a print
    /// ticket, and the job is followed to its end.
    /// </summary>
    [PdfPrinterFact]
    [SupportedOSPlatform("windows")]
    public async Task PrintsWithTheRequestedPaperAndReportsTheEnd()
    {
        var output = Path.Combine(Path.GetTempPath(), "pt-" + Guid.NewGuid().ToString("N") + ".pdf");
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(1));
            var renderer = new DocumentRenderService();
            var options = new PrintingToolsOptions { AdapterFactory = () => new Win32PrintAdapter(renderer) { OutputFile = output } };
            var manager = new PrintManager(new DefaultPrintAdapterResolver(options), options);
            var request = new ReportDocument(new ReportOptions { Paper = new PageMediaSize("A5", 419.5, 595.3) }).AddParagraph("A5").CreatePrintRequest("A5 test");
            request.Options!.PrinterName = PdfPrinterFactAttribute.Printer;

            // A wrong DocumentProperties flag opens the driver's settings window here and waits for a user.
            var session = await manager.RequestSessionAsync(request, timeout.Token).WaitAsync(timeout.Token);
            Assert.Equal(PdfPrinterFactAttribute.Printer, session.Printer?.Name);
            Assert.Equal("A5", session.Ticket.PageMediaSize.Name);
            Assert.Empty(session.Ticket.Warnings);

            var end = new TaskCompletionSource<PrintJobEventArgs>(TaskCreationOptions.RunContinuationsAsynchronously);
            session.JobStatusChanged += (_, e) =>
            {
                if (e.Kind is PrintJobEventKind.Completed or PrintJobEventKind.Failed or PrintJobEventKind.Cancelled)
                {
                    end.TrySetResult(e);
                }
            };
            await manager.PrintAsync(session, timeout.Token).WaitAsync(timeout.Token);
            var last = await end.Task.WaitAsync(timeout.Token);
            Assert.True(last.Kind == PrintJobEventKind.Completed, last.Message);

            var pdf = System.Text.Encoding.Latin1.GetString(await ReadOutputAsync(output, timeout.Token));
            var box = System.Text.RegularExpressions.Regex.Match(pdf, @"/MediaBox\s*\[\s*0\s+0\s+([\d.]+)\s+([\d.]+)");
            Assert.True(box.Success, "The PDF has no readable page size.");
            Assert.Equal(419.5, double.Parse(box.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture), 2d);
            Assert.Equal(595.3, double.Parse(box.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture), 2d);
        }
        finally
        {
            File.Delete(output);
        }
    }

    private static async Task<byte[]> ReadOutputAsync(string output, CancellationToken cancellationToken)
    {
        // The spooler writes the file after the job has been handed over, and keeps it open until it is complete.
        var pdf = Array.Empty<byte>();
        while (pdf.Length == 0)
        {
            await Task.Delay(100, cancellationToken);
            try
            {
                pdf = await File.ReadAllBytesAsync(output, cancellationToken);
            }
            catch (IOException)
            {
                // not there yet, or still being written
            }
        }

        return pdf;
    }
}

/// <summary>
/// A test that needs Windows and its PDF printer, and is reported as skipped without them. CI sets
/// <c>PRINTINGTOOLS_REQUIRE_PDF_PRINTER</c> so that a missing printer fails the test there instead.
/// </summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class PdfPrinterFactAttribute : FactAttribute
{
    public const string Printer = "Microsoft Print to PDF";

    public PdfPrinterFactAttribute()
    {
        if (Environment.GetEnvironmentVariable("PRINTINGTOOLS_REQUIRE_PDF_PRINTER") != "1" && !HasPrinter())
        {
            Skip = $"Needs Windows with the '{Printer}' printer.";
        }
    }

    private static bool HasPrinter() =>
        OperatingSystem.IsWindows()
        && new Win32PrintAdapter().GetPrintersAsync().GetAwaiter().GetResult().Any(p => string.Equals(p.Name, Printer, StringComparison.OrdinalIgnoreCase));
}
