using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using PrintingTools.Core;
using PrintingTools.Windows.Interop;
using Xunit;
using static PrintingTools.Windows.Interop.Win32NativeMethods;

namespace PrintingTools.Windows.Tests;

public class PrintJobTests
{
    [Theory]
    [InlineData(0x0000, PrintJobState.Pending)]
    [InlineData(0x0008, PrintJobState.Pending)] // spooling
    [InlineData(0x0010, PrintJobState.Processing)]
    [InlineData(0x0001, PrintJobState.PendingHeld)]
    [InlineData(0x0012, PrintJobState.Stopped)] // printing, with an error
    [InlineData(0x0020, PrintJobState.Stopped)] // offline
    [InlineData(0x0040, PrintJobState.Stopped)] // out of paper
    [InlineData(0x0090, PrintJobState.Completed)] // printing and printed
    [InlineData(0x1000, PrintJobState.Completed)]
    [InlineData(0x0006, PrintJobState.Canceled)] // deleting, with an error
    public void SpoolerFlagsBecomeOneState(int status, PrintJobState expected) => Assert.Equal(expected, SpoolerJobs.ToState((JobStatus)status));

    [Fact]
    public void JobKeepsWhatTheSpoolerReports()
    {
        var job = SpoolerJobs.ToJobInfo(new JOB_INFO_2
        {
            JobId = 7,
            pDocument = "Report",
            pUserName = "ada",
            Status = 0x0050,
            Position = 2,
            TotalPages = 5,
            PagesPrinted = 1,
            Submitted = new SYSTEMTIME { Year = 2026, Month = 12, Day = 10, Hour = 14, Minute = 30 },
        });
        Assert.Equal((7, "Report", "ada", 2, 5, 1), (job.Id, job.Name, job.User, job.Position, job.TotalPages, job.PagesPrinted));
        Assert.Equal(new DateTimeOffset(2026, 12, 10, 14, 30, 0, TimeSpan.Zero), job.SubmittedAt);
        Assert.Equal("Printing, PaperOut", job.StateReasons);

        // Nothing but the number is certain, and a driver's own text wins over the flags.
        var bare = SpoolerJobs.ToJobInfo(new JOB_INFO_2 { JobId = 8, pStatus = "Warming up" });
        Assert.Equal(("Job 8", "Warming up"), (bare.Name, bare.StateReasons));
        Assert.Null(bare.SubmittedAt);
    }

    [Theory]
    [InlineData(0u, 0u, true)]
    [InlineData(0u, 0x400u, true)] // printing
    [InlineData(0x400u, 0u, false)] // "Use printer offline"
    [InlineData(0u, 0x1u, false)] // paused
    [InlineData(0u, 0x80u, false)]
    public void PrinterIsOnlineUnlessTheSpoolerSaysOtherwise(uint attributes, uint status, bool expected) =>
        Assert.Equal(expected, new Win32Printer("Office", "", "", "", "", (PrinterAttributes)attributes, (PrinterStatus)status, false).IsOnline);

    [Fact]
    public async Task JobsNeedWindows()
    {
        if (!OperatingSystem.IsWindows())
        {
            IPrintJobAdapter adapter = new Win32PrintAdapter();
            await Assert.ThrowsAsync<PlatformNotSupportedException>(() => adapter.GetJobsAsync("any"));
            await Assert.ThrowsAsync<PlatformNotSupportedException>(() => adapter.GetJobAsync("any", 1));
            await Assert.ThrowsAsync<PlatformNotSupportedException>(() => adapter.CancelJobAsync("any", 1));
        }
    }

    /// <summary>
    /// Uses a job that stays open without data, so it is in the queue for as long as the test needs it and nothing is printed.
    /// </summary>
    [PdfPrinterFact]
    [SupportedOSPlatform("windows")]
    public async Task ListsAndCancelsAJobInTheRealQueue()
    {
        var printer = new PrinterId(PdfPrinterFactAttribute.Printer);
        var output = Path.Combine(Path.GetTempPath(), "pt-" + Guid.NewGuid().ToString("N") + ".pdf");
        var name = "PrintingTools job " + Guid.NewGuid().ToString("N");
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(1));
        var adapter = new Win32PrintAdapter();
        IPrintJobAdapter jobs = adapter;
        // The printer is local and not shared, like most are.
        var printers = await adapter.GetPrintersAsync(timeout.Token);
        Assert.Contains(PdfPrinterFactAttribute.Printer, printers.Select(p => p.Name));
        Assert.True(printers.Single(p => p.Name == PdfPrinterFactAttribute.Printer).IsOnline);

        int id;
        Assert.True(OpenPrinter(printer.Value, out var opened, IntPtr.Zero));
        using (var handle = new PrinterHandle(opened))
        {
            id = StartDocPrinter(handle.DangerousGetHandle(), 1, new DocInfo { Name = name, OutputFile = output, DataType = "RAW" });
            Assert.True(id > 0, new Win32Exception(Marshal.GetLastPInvokeError()).Message);

            var before = DateTimeOffset.UtcNow;
            var listed = Assert.Single(await jobs.GetJobsAsync(printer, cancellationToken: timeout.Token), j => j.Name == name);
            Assert.Equal(id, listed.Id);
            Assert.Equal(Environment.UserName, listed.User, ignoreCase: true);
            Assert.InRange(listed.SubmittedAt!.Value, before.AddMinutes(-2), before.AddMinutes(2));
            Assert.Equal(name, (await jobs.GetJobAsync(printer, id, timeout.Token))?.Name);

            await jobs.CancelJobAsync(printer, id, timeout.Token);
            Assert.DoesNotContain(await jobs.GetJobsAsync(printer, cancellationToken: timeout.Token), j => j.Id == id);
        }

        while (await jobs.GetJobAsync(printer, id, timeout.Token) is not null)
        {
            await Task.Delay(100, timeout.Token);
        }

        await Assert.ThrowsAsync<Win32Exception>(() => jobs.CancelJobAsync(printer, id, timeout.Token));
        await Assert.ThrowsAsync<Win32Exception>(() => jobs.GetJobsAsync("PrintingTools no such printer", cancellationToken: timeout.Token));
        File.Delete(output);
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private sealed class DocInfo
    {
        public string? Name;
        public string? OutputFile;
        public string? DataType;
    }

    [DllImport("winspool.drv", EntryPoint = "StartDocPrinterW", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern int StartDocPrinter(IntPtr printer, int level, [In] DocInfo document);
}
