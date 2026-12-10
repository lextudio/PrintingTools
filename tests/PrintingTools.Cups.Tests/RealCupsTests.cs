using System.Collections.Concurrent;
using PrintingTools.Core;
using PrintingTools.Cups;
using PrintingTools.Cups.Ipp;
using PrintingTools.Documents;
using Xunit;

namespace PrintingTools.Cups.Tests;

/// <summary>
/// Prints through the machine's real CUPS server to a virtual printer. CI sets up the queue, makes it the user's default and
/// sets the two variables (see <c>.github/scripts/setup-cups-printer.sh</c>); without them the test is reported as skipped.
/// </summary>
public class RealCupsTests
{
    [CupsPrinterFact]
    public async Task ConsoleDocumentReachesThePrinter()
    {
        var queue = Environment.GetEnvironmentVariable(CupsPrinterFactAttribute.QueueVariable)!;
        var spool = Environment.GetEnvironmentVariable(CupsPrinterFactAttribute.SpoolVariable)!;
        var before = Directory.GetFiles(spool).ToHashSet();
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));

        using var client = new IppClient();
        Assert.True(File.Exists(client.UnixSocketPath), $"The CUPS socket '{client.UnixSocketPath}' does not exist.");
        var adapter = new CupsPrintAdapter(client, new DocumentRenderService(), TimeSpan.FromMilliseconds(200));

        // No printer is named, so this also checks that the user's default is found.
        var request = new ReportDocument().AddHeading("Console").AddParagraph("Printed without a UI framework.").CreatePrintRequest("PrintingTools test");
        var session = await adapter.CreateSessionAsync(request, timeout.Token);
        Assert.Equal(queue, session.Printer?.Id.Value);

        var events = new ConcurrentQueue<string>();
        var finished = new TaskCompletionSource<PrintJobEventKind>(TaskCreationOptions.RunContinuationsAsynchronously);
        session.JobStatusChanged += (_, e) =>
        {
            events.Enqueue($"{e.Kind}: {e.Message}");
            if (e.Kind is PrintJobEventKind.Completed or PrintJobEventKind.Failed or PrintJobEventKind.Cancelled)
            {
                finished.TrySetResult(e.Kind);
            }
        };
        await adapter.PrintAsync(session, timeout.Token);
        var result = await finished.Task.WaitAsync(timeout.Token);
        Assert.True(result == PrintJobEventKind.Completed, string.Join(Environment.NewLine, events));

        var jobs = await adapter.GetJobsAsync(new PrinterId(queue), includeCompleted: true, timeout.Token);
        var job = Assert.Single(jobs, j => j.Name == "PrintingTools test" && j.State == PrintJobState.Completed);
        Assert.Equal(Environment.UserName, job.User);
        Assert.Equal("PrintingTools test", (await adapter.GetJobAsync(new PrinterId(queue), job.Id, timeout.Token))?.Name);

        var received = Assert.Single(Directory.GetFiles(spool).Except(before));
        Assert.True((await File.ReadAllBytesAsync(received, timeout.Token)).AsSpan().StartsWith("%PDF-"u8), $"'{received}' is not a PDF file.");
    }
}

/// <summary>A test that needs the virtual CUPS printer, and is reported as skipped without it.</summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class CupsPrinterFactAttribute : FactAttribute
{
    public const string QueueVariable = "PRINTINGTOOLS_CUPS_QUEUE";
    public const string SpoolVariable = "PRINTINGTOOLS_CUPS_SPOOL";

    public CupsPrinterFactAttribute()
    {
        if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable(QueueVariable)) || string.IsNullOrEmpty(Environment.GetEnvironmentVariable(SpoolVariable)))
        {
            Skip = $"Needs a virtual CUPS printer ({QueueVariable} and {SpoolVariable}).";
        }
    }
}
