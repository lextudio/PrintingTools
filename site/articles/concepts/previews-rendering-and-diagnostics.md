---
title: "Previews, Rendering, and Diagnostics"
---

# Previews, Rendering, and Diagnostics

## Renderers

An <xref:PrintingTools.Core.Rendering.IPrintRenderService> draws pages. Each renderer draws its own content types:

| Renderer | Content | PDF | XPS | Bitmaps |
| --- | --- | --- | --- | --- |
| `DocumentRenderService` | `ReportDocument` pages | Vector | Vector | Not supported |
| `WpfRenderService` | WPF visuals | One image per page | Yes | Yes |

The CUPS adapter asks for a PDF, and the Windows adapter for an XPS package. Content that the renderer cannot draw fails with
`NotSupportedException` before anything is sent.

## Previews

With `DocumentRenderService`, create the PDF and show it in a PDF viewer. It contains the same pages as the print:

```csharp
var session = await manager.RequestSessionAsync(report.CreatePrintRequest());
var pages = PrintRenderPipeline.CollectPages(session, new Vector(96, 96));
byte[] pdf = renderer.CreatePdf(pages);
```

`PrintRenderPipeline` is in `PrintingTools.Core.Rendering` and `Vector` in `PrintingTools.Core.Geometry`. `CollectPages` applies
the page range and the N-up, booklet or poster layout.

With a renderer that creates bitmaps, `CreatePreviewAsync` returns a <xref:PrintingTools.Core.PrintPreviewModel> with one image per
sheet at 144 DPI. It also contains the PDF when `PrintOptions.UseVectorRenderer` is true. `DocumentRenderService` cannot create
bitmaps, so there the call throws `NotSupportedException`.

PrintingTools has no preview window.

## Diagnostics

Problems that do not stop the app are reported to <xref:PrintingTools.Core.PrintDiagnostics>. Register a sink, or set
`PrintingToolsOptions.DiagnosticSink`:

```csharp
PrintDiagnostics.RegisterSink(e => Console.Error.WriteLine($"[{e.Category}] {e.Message} {e.Exception?.Message}"));
```

| Category | Reports |
| --- | --- |
| `CupsPrintAdapter` | No connection to CUPS, queues with unusable attributes, jobs without a printer |
| `Win32PrintAdapter` | Failed spooler calls, dialog problems, the status of jobs |
| `Documents` | Installed fonts that cannot be used, characters that no font has |

Register the sink before looking for the cause of a problem. On Windows many failures are reported only here and through
`JobStatusChanged`.

## Related

- [Print Session Lifecycle](print-session-lifecycle.md)
- [Troubleshooting](../guides/troubleshooting.md)
