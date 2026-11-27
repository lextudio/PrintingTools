# lextudio fork: UI-neutral PrintingTools for LibreWPF

This fork turns PrintingTools into a UI-framework-neutral printing layer that LibreWPF's `System.Printing`
builds on, and replaces the Avalonia UI with WPF. Upstream: https://github.com/wieslawsoltes/PrintingTools (MIT,
see `LICENSE`; the original copyright notice stays).

## Layers

| Package | UI framework | Status |
|---|---|---|
| `PrintingTools.Core` | none | **Done.** No Avalonia/Skia reference. Geometry (`PrintingTools.Core.Geometry`), `IPrintContent` model (visual-tree content is opaque; N-up sheets, poster tiles and blank pages are data), `IPrintRenderService` for bitmaps/XPS/PDF, pagination, ticket/capability/option models. |
| `PrintingTools.Windows` | none | **Done (compiles; untested on Windows).** Win32 queue discovery, capability inspection, spool submission and job monitoring are unchanged; the Skia XPS/PDF exporters are gone and the adapter takes an `IPrintRenderService` (`Win32PrintAdapterFactory(renderService)`). No Skia or Avalonia package reference. |
| CUPS/IPP adapter (Linux + macOS) | none | Pending: replaces `src/PrintingTools.Linux` (shells out to `lp`/`lpoptions`) and `src/PrintingTools.MacOS` (Objective-C++ bridge) with a managed IPP client. |
| `PrintingTools.Wpf` | WPF | Pending: `IPrintContent` over `Visual`/`DocumentPaginator`, `IPrintRenderService` over XPS, layout hints as attached properties, page setup and preview dialogs. Replaces `PrintingTools.UI` and the Avalonia bootstrapper (removed). It references LibreWPF at project level (`$(LibreWpfRoot)`, i.e. this repo checked out as LibreWPF's `external/PrintingTools`), not through NuGet packages, and the old `exten/wpf` submodule is gone. |

## Removed in this fork

`src/PrintingTools.UI`, `src/PrintingTools` (Avalonia bootstrapper), `samples/AvaloniaSample`,
`tests/PrintingTools.Tests` (Avalonia headless tests), `IVectorPageRenderer` (folded into `IPrintRenderService.CreatePdf`) and the `exten/Avalonia` and `exten/wpf` submodules. They remain in the upstream
history and on the `upstream` remote.

## Notes

- Build with the .NET 10 SDK (`global.json` rolls forward from 10.0.100).
- `dotnet test tests/PrintingTools.Core.Tests` covers geometry, page metrics, layout hints, N-up and poster
  pagination, and the poster/page transform math.
