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
            await XpsPrintJob.SubmitAsync(PdfPrinterFactAttribute.Printer, "PrintingTools test", xps, output, timeout.Token);

            // The spooler writes the file after the job has been handed over, and keeps it open until it is complete.
            var pdf = Array.Empty<byte>();
            while (pdf.Length == 0)
            {
                await Task.Delay(100, timeout.Token);
                try
                {
                    pdf = await File.ReadAllBytesAsync(output, timeout.Token);
                }
                catch (IOException)
                {
                    // not there yet, or still being written
                }
            }

            Assert.True(pdf.AsSpan().StartsWith("%PDF-"u8), "The driver did not write a PDF file.");
        }
        finally
        {
            File.Delete(output);
        }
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
