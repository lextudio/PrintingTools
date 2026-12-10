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
    /// Sends a console-made document through the real spooler and a driver that does not take XPS, into a file. Does nothing
    /// where Windows or that printer is missing.
    /// </summary>
    [Fact]
    public async Task WindowsConvertsTheXpsForTheDriver()
    {
        const string printer = "Microsoft Print to PDF";
        if (!OperatingSystem.IsWindows() || (await new Win32PrintAdapter().GetPrintersAsync()).All(p => p.Name != printer))
        {
            return;
        }

        var output = Path.Combine(Path.GetTempPath(), "pt-" + Guid.NewGuid().ToString("N") + ".pdf");
        try
        {
            var xps = new ReportDocument().AddHeading("Console").AddParagraph("Printed without a UI framework.").ToXps();
            using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(1));
            await XpsPrintJob.SubmitAsync(printer, "PrintingTools test", xps, output, timeout.Token);

            // The spooler writes the file after the job has been handed over.
            while (!File.Exists(output) || new FileInfo(output).Length == 0)
            {
                await Task.Delay(100, timeout.Token);
            }
        }
        finally
        {
            File.Delete(output);
        }
    }
}
