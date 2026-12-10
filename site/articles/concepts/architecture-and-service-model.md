---
title: "Architecture and Service Model"
---

# Architecture and Service Model

PrintingTools separates three jobs: describing pages, drawing them, and sending them to a printer.

| Job | Type | Implementations |
| --- | --- | --- |
| Describe a page | <xref:PrintingTools.Core.IPrintContent> | `ReportDocument` pages, WPF visuals, your own |
| Draw pages as PDF, XPS or bitmaps | <xref:PrintingTools.Core.Rendering.IPrintRenderService> | `DocumentRenderService`, `WpfRenderService`, your own |
| Talk to the print system | <xref:PrintingTools.Core.IPrintAdapter> | `CupsPrintAdapter`, the Windows adapter, your own |

## Assemblies

| Assembly | Responsibility |
| --- | --- |
| `PrintingTools.Core` | Documents, sessions, tickets, capabilities, pagination and diagnostics. It never draws. |
| `PrintingTools.Documents` | Lays out text, tables and images, and writes them as PDF and XPS. |
| `PrintingTools.Cups` | Prints on Linux and macOS over IPP. |
| `PrintingTools.Windows` | Prints on Windows through the spooler and the XPS Print API. |
| `PrintingTools.Wpf` | Content and rendering for WPF on LibreWPF. Available from source only. |

Every assembly references only `PrintingTools.Core`, so an app takes just the parts it needs.

## Configuration

<xref:PrintingTools.Core.PrintServiceRegistry> holds the configuration of the process, and `EnsureManager()` returns the
<xref:PrintingTools.Core.IPrintManager> that uses it. Set it up once, before the first print:

```csharp
using PrintingTools.Core;
using PrintingTools.Cups;
using PrintingTools.Documents;
using PrintingTools.Windows;

var renderer = new DocumentRenderService();
PrintServiceRegistry.Configure(new PrintingToolsOptions
{
    RenderService = renderer,
    AdapterFactory = () => (OperatingSystem.IsWindows()
        ? new Win32PrintAdapterFactory(renderer).CreateAdapter()
        : new CupsPrintAdapterFactory(renderer).CreateAdapter())!,
});
var manager = PrintServiceRegistry.EnsureManager();
```

- Adapters are not found automatically. Without an `AdapterFactory` every call fails with `NotSupportedException`.
- `CreateAdapter()` returns null on a system that the adapter does not support.
- The factory is called for each operation, so it can be called many times.
- Pass the renderer to the adapter as well, because the adapter is what draws the pages. Finding printers works without a
  renderer.
- `Configure` copies the options, so later changes to the object have no effect.

An app that prefers dependency injection can create a <xref:PrintingTools.Core.PrintManager> itself, with a
<xref:PrintingTools.Core.DefaultPrintAdapterResolver>, and leave the registry alone.

## Related

- [Print Session Lifecycle](print-session-lifecycle.md)
- [Adapter Extensibility](../advanced/adapter-extensibility.md)
