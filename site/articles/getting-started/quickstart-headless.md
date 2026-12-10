---
title: "Quickstart Headless"
---

# Quickstart Headless

Print or create PDF files from a console app, a service or a container. None of the packages below reference a UI
framework.

## 1. Reference the projects

- `PrintingTools.Documents` lays out text, tables and images and writes PDF and XPS.
- `PrintingTools.Cups` prints on Linux and macOS.
- `PrintingTools.Windows` prints on Windows.

An app that only creates files needs `PrintingTools.Documents` alone.

## 2. Create a document

```csharp
using PrintingTools.Core;
using PrintingTools.Documents;

var report = new ReportDocument(new ReportOptions
    {
        Paper = CommonPageMediaSizes.A4,
        Title = "Orders",
        Footer = "{page} / {pages}",
    })
    .AddHeading("Orders")
    .AddParagraph("Text wraps at the margins and continues on the next page.")
    .AddTable(
        [new("Product", 3), new("Quantity", 1, HorizontalAlignment.Right)],
        [["Paper", "12"], ["Toner", "2"]]);

File.WriteAllBytes("orders.pdf", report.ToPdf());
```

## 3. Print it

```csharp
using PrintingTools.Cups;

var renderer = new DocumentRenderService();
PrintServiceRegistry.Configure(new PrintingToolsOptions
{
    RenderService = renderer,
    AdapterFactory = () => new CupsPrintAdapterFactory(renderer).CreateAdapter()!, // Win32PrintAdapterFactory on Windows
});

var manager = PrintServiceRegistry.EnsureManager();
var request = report.CreatePrintRequest();
request.PreferredPrinterId = new PrinterId("office"); // leave out for the default printer
var session = await manager.RequestSessionAsync(request);
await manager.PrintAsync(session);
```

`PrintAsync` returns when the job is submitted. Subscribe to `session.JobStatusChanged`, and keep the process alive, to
learn how the job ends.

## Print a PDF you already have

On Linux and macOS a finished PDF goes to the queue unchanged:

```csharp
var submitter = (IPrintDocumentSubmitter)new CupsPrintAdapterFactory().CreateAdapter()!;
await submitter.SubmitDocumentAsync("office", File.ReadAllBytes("orders.pdf"), "application/pdf", "Orders");
```

The Windows adapter accepts finished XPS documents (`application/vnd.ms-package.xps-document`) but not PDF, because
Windows does not convert PDF for printers.

## Fonts

Documents embed the glyphs they use. `FontSet.Default` looks for well-known installed fonts, with fallbacks for Chinese,
Japanese and Korean. Minimal containers often have no fonts at all; install some, or ship your own:

```csharp
var fonts = new FontSet(
    DocumentFont.FromFile("fonts/NotoSans-Regular.ttf"),
    bold: DocumentFont.FromFile("fonts/NotoSans-Bold.ttf"),
    fallbacks: [DocumentFont.FromFile("fonts/NotoSansSC-Regular.ttf")]);
var report = new ReportDocument(new ReportOptions { Fonts = fonts });
```

Text is not shaped, so scripts that need it (Arabic, Hebrew, Indic scripts, Thai) do not print correctly.

## Sample

`samples/ConsolePrint` lists printers, exports PDF and XPS files, and prints text files, PDF files and a demo report:

```bash
dotnet run --project samples/ConsolePrint -- export demo.pdf
```
