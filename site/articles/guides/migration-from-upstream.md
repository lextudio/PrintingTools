---
title: "Migration from Upstream"
---

# Migration from Upstream

The [original PrintingTools](https://github.com/wieslawsoltes/PrintingTools) prints Avalonia visuals. This fork has no Avalonia
support. If your app prints Avalonia controls, stay with the original project.

| Original project | This fork |
| --- | --- |
| `PrintingTools.Core` package | `LeXtudio.PrintingTools.Core` package; the assembly and the namespace keep their name |
| `PrintingTools.Windows` package | `LeXtudio.PrintingTools.Windows` package |
| `PrintingTools.MacOS`, `PrintingTools.Linux` | `PrintingTools.Cups` |
| `PrintingTools`, with `UsePrintingTools(...)` | `PrintServiceRegistry.Configure`, with an `AdapterFactory` |
| `PrintingTools.UI` | Removed, no replacement |
| `PrintDocument.FromVisual` | `PrintDocument.FromContent`, with an <xref:PrintingTools.Core.IPrintContent> |
| `IVectorPageRenderer` and the Skia exporters | <xref:PrintingTools.Core.Rendering.IPrintRenderService> |

An app cannot use packages of both projects, because they contain assemblies with the same names.

Behaviour that changed:

- A renderer must be configured. `PrintingTools.Core` no longer draws anything.
- macOS has no print panel and no native preview. Printing goes through CUPS, as on Linux.
- Posters use square grids. See [Pagination and Layout Model](../concepts/pagination-and-layout-model.md).

The [changelog](https://github.com/lextudio/PrintingTools/blob/openavalon/CHANGELOG.md) lists all changes.

## Related

- [Installation](../getting-started/installation.md)
- [Architecture and Service Model](../concepts/architecture-and-service-model.md)
