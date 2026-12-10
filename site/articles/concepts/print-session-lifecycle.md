---
title: "Print Session Lifecycle"
---

# Print Session Lifecycle

A <xref:PrintingTools.Core.PrintSession> is one document on its way to one printer.

## Request a session

```csharp
var request = report.CreatePrintRequest("Orders");
request.PreferredPrinterId = new PrinterId("office"); // leave out for the default printer
request.Ticket!.Copies = 2;
request.Ticket.Duplex = DuplexingMode.TwoSidedLongEdge;

var session = await manager.RequestSessionAsync(request);
foreach (var warning in session.Ticket.Warnings)
{
    Console.WriteLine(warning.Message);
}
```

`RequestSessionAsync` finds the printer, reads its capabilities, and compares the ticket with them. A setting that the printer
does not support is replaced, and `session.Ticket.Warnings` says so. When the requested printer does not exist, the session
uses the default printer, so check `session.Printer` if that matters. It is null when there is no printer at all.

## Options and ticket

A request has two sets of settings, and nothing copies values from one to the other:

| | Controls | Examples |
| --- | --- | --- |
| <xref:PrintingTools.Core.PrintOptions> | How the pages are laid out and drawn | Paper size in inches, margins, page range, N-up |
| <xref:PrintingTools.Core.PrintTicketModel> | What the printer is asked to do | Paper, copies, duplex, colour |

Set the paper and the orientation in both. `ReportDocument.CreatePrintRequest` does this for you.

The Windows adapter does not send the ticket yet. See [Windows](../platforms/windows.md).

## Print

```csharp
var finished = new TaskCompletionSource<PrintJobEventKind>();
session.JobStatusChanged += (_, e) =>
{
    Console.WriteLine($"{e.Kind}: {e.Message}");
    if (e.Kind is PrintJobEventKind.Completed or PrintJobEventKind.Failed or PrintJobEventKind.Cancelled)
    {
        finished.TrySetResult(e.Kind);
    }
};

await manager.PrintAsync(session);
await Task.WhenAny(finished.Task, Task.Delay(TimeSpan.FromMinutes(1)));
```

`PrintAsync` returns when the job has been submitted, not when it has been printed. The process must stay alive to receive the
later events. Always wait with a time limit: the last event can be `Unknown` when the system stops reporting the job.

A job that cannot be submitted raises `Failed`. The CUPS adapter also throws; the Windows adapter only raises the event.

`PrintOptions.ShowPrintDialog` is true by default, and `CreatePrintRequest` sets it to false. With true, Windows shows its print
dialog first. CUPS has no dialog.

## Write a file instead

```csharp
request.Options!.PdfOutputPath = "orders.pdf";
request.Options.ShowPrintDialog = false;
```

With these options `PrintAsync` writes the file and does not print. On Windows a name that ends in `.xps` creates an XPS file.
If you only need a file, `ReportDocument.ToPdf()` is simpler.

## Follow and cancel jobs

The CUPS adapter implements <xref:PrintingTools.Core.IPrintJobAdapter>:

```csharp
var jobs = (IPrintJobAdapter)new CupsPrintAdapterFactory().CreateAdapter()!;
foreach (var job in await jobs.GetJobsAsync("office"))
{
    Console.WriteLine($"{job.Id} {job.Name} {job.State}");
}

await jobs.CancelJobAsync("office", jobId: 42);
```

## Related

- [Pagination and Layout Model](pagination-and-layout-model.md)
- [Troubleshooting](../guides/troubleshooting.md)
