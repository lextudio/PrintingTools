---
title: "Printing from WPF"
---

# Printing from WPF

There are two ways to print from a WPF app.

## Use documents

`PrintingTools.Documents` and `PrintingTools.Windows` do not depend on WPF and work in any .NET 10 app, including WPF apps on
Microsoft's WPF. This suits reports, lists and labels. Follow the
[headless quickstart](../getting-started/quickstart-headless.md).

## Print visuals on LibreWPF

`PrintingTools.Wpf` prints existing WPF visuals on [LibreWPF](https://github.com/lextudio/LibreWPF). It is available from source only
and needs a LibreWPF checkout; the repository's
[README](https://github.com/lextudio/PrintingTools/blob/openavalon/README.md) explains how to build it.

```csharp
using PrintingTools.Core;
using PrintingTools.Wpf;

var renderer = new WpfRenderService();
var document = PrintDocument.FromContent(new WpfVisualContent(panel));
var request = new PrintRequest(document) { Description = "Invoice" };
```

Use `renderer` in the configuration shown in
[Architecture and Service Model](../concepts/architecture-and-service-model.md).

The attached properties of `PrintLayout` (`IsPrintable`, `IsPageBreakAfter`, `Scale`, `Margins` and `SelectionBounds`) control how a
visual is printed. PDF files contain one image per page, at 200 DPI unless you set `WpfRenderService.PdfDpi`.

Call the manager on the thread that owns the visuals.

## Coming from System.Printing

| WPF | PrintingTools |
| --- | --- |
| `PrintDialog` | `PrintOptions.ShowPrintDialog`, on Windows only |
| `PrintServer`, `PrintQueue` | <xref:PrintingTools.Core.IPrintManager> and <xref:PrintingTools.Core.PrinterInfo> |
| `PrintTicket` | <xref:PrintingTools.Core.PrintTicketModel> |
| `PrintCapabilities` | <xref:PrintingTools.Core.PrintCapabilities> |
| `DocumentPaginator` | <xref:PrintingTools.Core.Pagination.IPrintPaginator> |
| `FlowDocument` | <xref:PrintingTools.Documents.ReportDocument>, for text, tables and images |
| `XpsDocumentWriter` | <xref:PrintingTools.Core.IPrintDocumentSubmitter>, for finished documents |
| `DocumentViewer` | No replacement |

These types are not compatible with each other. The table only shows where to look.

## Related

- [Windows](../platforms/windows.md)
- [Pagination and Layout Model](../concepts/pagination-and-layout-model.md)
