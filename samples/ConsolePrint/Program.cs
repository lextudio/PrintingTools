using PrintingTools.Core;
using PrintingTools.Core.Rendering;
using PrintingTools.Cups;
using PrintingTools.Documents;
using PrintingTools.Windows;

// Prints from a console app: no WPF, no LibreWPF, no native libraries.
//
//   ConsolePrint list                          show the printers
//   ConsolePrint export OUT.pdf [FILE.txt]     write a PDF (or .xps on Windows); the demo report without FILE
//   ConsolePrint print [FILE] [PRINTER]        print a text file, a finished PDF, or the demo report

var renderer = new DocumentRenderService();
PrintServiceRegistry.Configure(new PrintingToolsOptions
{
    RenderService = renderer,
    AdapterFactory = () => CreateAdapter(renderer),
    DiagnosticSink = e => Console.Error.WriteLine($"[{e.Category}] {e.Message} {e.Exception?.Message}"),
});
var manager = PrintServiceRegistry.EnsureManager();

switch (args)
{
    case ["list"]:
        foreach (var printer in await manager.GetPrintersAsync())
        {
            Console.WriteLine($"{(printer.IsDefault ? "*" : " ")} {printer.Id}  ({printer.Name}){(printer.IsOnline ? "" : "  offline")}");
        }

        return 0;

    case ["export", var output, .. var rest]:
        var exported = CreateReport(rest.FirstOrDefault());
        File.WriteAllBytes(output, output.EndsWith(".xps", StringComparison.OrdinalIgnoreCase) ? exported.ToXps() : exported.ToPdf());
        Console.WriteLine($"Wrote {Path.GetFullPath(output)}");
        return 0;

    case ["print", .. var rest]:
        return await PrintAsync(rest.ElementAtOrDefault(0), rest.ElementAtOrDefault(1));

    default:
        Console.Error.WriteLine("Usage: ConsolePrint list | export OUT.pdf [FILE.txt] | print [FILE] [PRINTER]");
        return 2;
}

static IPrintAdapter CreateAdapter(IPrintRenderService? renderer) =>
    (OperatingSystem.IsWindows() ? new Win32PrintAdapterFactory(renderer).CreateAdapter() : new CupsPrintAdapterFactory(renderer).CreateAdapter())
    ?? throw new PlatformNotSupportedException("There is no print adapter for this system.");

async Task<int> PrintAsync(string? file, string? printerName)
{
    if (file is not null && Path.GetExtension(file).Equals(".pdf", StringComparison.OrdinalIgnoreCase))
    {
        // A finished document goes to the queue as it is, without layout or rendering.
        if (CreateAdapter(null) is not IPrintDocumentSubmitter submitter)
        {
            Console.Error.WriteLine("This platform cannot submit finished documents.");
            return 1;
        }

        var printers = await manager.GetPrintersAsync();
        var printer = printerName is null
            ? printers.FirstOrDefault(p => p.IsDefault)
            : printers.FirstOrDefault(p => p.Id == printerName || p.Name == printerName);
        if (printer is null)
        {
            Console.Error.WriteLine("No such printer, or no default printer.");
            return 1;
        }

        var submitted = await submitter.SubmitDocumentAsync(printer.Id, await File.ReadAllBytesAsync(file), "application/pdf", Path.GetFileName(file));
        Console.WriteLine($"Submitted job {submitted.JobId} to {printer.Name}.");
        return 0;
    }

    var request = CreateReport(file).CreatePrintRequest();
    request.Options!.PrinterName = printerName;
    var session = await manager.RequestSessionAsync(request);
    var finished = new TaskCompletionSource<PrintJobEventKind>();
    session.JobStatusChanged += (_, e) =>
    {
        Console.WriteLine($"{e.Kind}: {e.Message}");
        if (e.Kind is PrintJobEventKind.Completed or PrintJobEventKind.Failed or PrintJobEventKind.Cancelled)
        {
            finished.TrySetResult(e.Kind);
        }
    };
    if (session.Printer is null)
    {
        Console.Error.WriteLine("No printer is available.");
        return 1;
    }

    await manager.PrintAsync(session);
    // The process must stay alive to see how the job ends; give up watching (not printing) after a minute.
    var result = await Task.WhenAny(finished.Task, Task.Delay(TimeSpan.FromMinutes(1))) == finished.Task ? finished.Task.Result : PrintJobEventKind.Unknown;
    return result is PrintJobEventKind.Failed or PrintJobEventKind.Cancelled ? 1 : 0;
}

static ReportDocument CreateReport(string? textFile)
{
    var report = new ReportDocument(new ReportOptions
    {
        Paper = CommonPageMediaSizes.A4,
        Title = textFile is null ? "Monthly report" : Path.GetFileName(textFile),
        Header = textFile is null ? "PrintingTools console sample" : Path.GetFileName(textFile),
        Footer = "{page} / {pages}",
    });
    if (textFile is not null)
    {
        return report.AddPreformatted(File.ReadAllText(textFile));
    }

    return report
        .AddHeading("Monthly report 月度报表")
        .AddParagraph("This page was laid out and written by a console app. Long text wraps at the margins, and text stays text in the PDF, so it can be searched and copied.")
        .AddParagraph("这份文档由控制台程序生成，不需要任何界面框架。中文会在页边自动换行，标点符号不会出现在行首；字体只嵌入实际用到的字形，所以文件很小。")
        .AddHeading("Orders 订单", 2)
        .AddTable(
            [new("No.", 1), new("Product 产品", 4), new("Quantity", 1.5, HorizontalAlignment.Right), new("Amount", 2, HorizontalAlignment.Right)],
            Enumerable.Range(1, 45).Select(i => new[] { $"{i}", i % 7 == 0 ? $"Item {i} with a description that is long enough to wrap onto a second line 较长的说明" : $"Item {i} 商品", $"{i * 3}", $"{i * 12.5:N2}" }))
        .AddHeading("Log", 2)
        .AddPreformatted("$ build --release\n  compiled 12 projects\n\twarnings: 0");
}
