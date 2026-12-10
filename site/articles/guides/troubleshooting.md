---
title: "Troubleshooting"
---

# Troubleshooting

Set `PrintingToolsOptions.DiagnosticSink` first. Many problems are reported only there.

| Symptom | Likely cause | What to do |
| --- | --- | --- |
| `NotSupportedException`: "... is not available on this platform" | No `AdapterFactory` is set, or it returned null | Configure `PrintServiceRegistry` before the first call, with the adapter for this system. |
| `InvalidOperationException`: "... need an IPrintRenderService" | The adapter was created without a renderer | Pass the renderer to the adapter factory too, not only to `PrintingToolsOptions`. |
| `NotSupportedException`: "... cannot draw content of type ..." | The content belongs to another renderer | Use the renderer that matches the content. |
| `NotSupportedException` from `CreatePreviewAsync` | `DocumentRenderService` creates no bitmaps | Show the PDF. See [Previews](../concepts/previews-rendering-and-diagnostics.md). |
| `InvalidOperationException`: "No usable font was found" | No fonts are installed, as in minimal containers | Install fonts, or pass a `FontSet` with your own font files. |
| Boxes instead of characters | No font has these characters | Add a font to the `fallbacks` of the `FontSet`. |
| Letters in the wrong order or not joined | The script needs shaping | Not supported. Arabic, Hebrew, Indic scripts and Thai are affected. |
| `NotSupportedException` when submitting a finished document | The adapter does not take this format | CUPS takes PDF, Windows takes XPS. |
| "does not accept application/pdf" | The CUPS queue takes no PDF | Check the filters or the driver of the queue. |
| No printers on Linux or macOS | CUPS is not reachable or has no queues | Compare with `lpstat -e`, and check `CUPS_SERVER`. |
| The job goes to another printer | The requested printer was not found | Check `session.Printer` before printing. |
| `PrintAsync` returns but nothing prints | The job failed later, or `PdfOutputPath` is set | Handle `JobStatusChanged`, and look at the diagnostics. |
| The process ends without job events | It did not wait | Wait for `JobStatusChanged`. See [Print Session Lifecycle](../concepts/print-session-lifecycle.md). |
| Copies or duplex are ignored on Windows | The Windows adapter does not send them yet | Set them in the printer's own settings. |

## Report a problem

Create an [issue](https://github.com/lextudio/PrintingTools/issues) with the diagnostics output, the operating system and the printer
model. `samples/ConsolePrint` often shows whether the cause is in the app or in the library.

## Related

- [Support Matrix](../platforms/support-matrix.md)
- [Console Sample](console-sample.md)
