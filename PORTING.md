# lextudio fork: UI-neutral PrintingTools for LibreWPF

This fork turns PrintingTools into a UI-framework-neutral printing layer that LibreWPF's `System.Printing`
builds on, and replaces the Avalonia UI with WPF. Upstream: https://github.com/wieslawsoltes/PrintingTools (MIT,
see `LICENSE`; the original copyright notice stays).

## Layers

| Package | UI framework | Status |
|---|---|---|
| `PrintingTools.Core` | none | **Done.** No Avalonia/Skia reference. Geometry (`PrintingTools.Core.Geometry`), `IPrintContent` model (visual-tree content is opaque; N-up sheets, poster tiles and blank pages are data), `IPrintRenderService` for bitmaps/XPS/PDF, pagination, ticket/capability/option models. |
| `PrintingTools.Windows` | none | **Done (compiles; untested on Windows).** Win32 queue discovery, capability inspection, spool submission and job monitoring are unchanged; the Skia XPS/PDF exporters are gone and the adapter takes an `IPrintRenderService` (`Win32PrintAdapterFactory(renderService)`). No Skia or Avalonia package reference. |
| `PrintingTools.Cups` (Linux + macOS) | none | **Done (tested against an in-process fake CUPS server and read-only against a real local CUPS).** Managed IPP/1.1 client, no libcups. Submission is `application/pdf` through Validate-Job + Print-Job: a real queue accepted PDF and rejected `application/oxps`. Replaces `src/PrintingTools.Linux` (shelled out to `lp`) and `src/PrintingTools.MacOS` (Objective-C++ bridge), which are removed. |
| `PrintingTools.Wpf` | WPF | **Compiles against LibreWPF; not run.** `WpfVisualContent` (`IPrintContent` + `IPrintContentInspector` over a `Visual`), `PrintLayout` attached properties, `WpfRenderService` (`RenderTargetBitmap` bitmaps, XPS through `XpsDocument`, raster PDF through a small built-in writer; vector PDF is future work). Page setup and preview dialogs are not written yet. It references LibreWPF at project level (`LibreWpfRoot`, default: this repo checked out as LibreWPF's `external/PrintingTools`; needs `artifacts/ref` and the `ProGPU.Wpf.Interop` project), not through NuGet packages. It is deliberately not in `PrintingTool.sln` so a plain restore works without LibreWPF. |

## Removed in this fork

`src/PrintingTools.UI`, `src/PrintingTools` (Avalonia bootstrapper), `src/PrintingTools.Linux`, `src/PrintingTools.MacOS`, all of `samples/` (the Avalonia sample and the Windows/Linux/macOS harnesses, which booted Avalonia),
`tests/PrintingTools.Tests` (Avalonia headless tests), `IVectorPageRenderer` (folded into `IPrintRenderService.CreatePdf`) and the `exten/Avalonia` and `exten/wpf` submodules. They remain in the upstream
history and on the `upstream` remote.

## Notes

- Build with the .NET 10 SDK (`global.json` rolls forward from 10.0.100).
- `dotnet test tests/PrintingTools.Core.Tests` covers geometry, page metrics, layout hints, N-up and poster
  pagination, and the poster/page transform math.

- `PrintingTools.Wpf` is verified by compiling and by `tests/PrintingTools.Wpf.Tests` (`dotnet test tests/PrintingTools.Wpf.Tests -p:LibreWpfRoot=<built LibreWPF checkout>/`; 12 pass, 1 skipped). The test host cannot load LibreWPF's `WindowsBase` 11.0.0.0 next to the shared framework's identical version, so `tests/PrintingTools.Wpf.RuntimeProbe` (this layer's sources plus a `Probe` class) is loaded into an isolated `AssemblyLoadContext` (`AlcHost`) that resolves LibreWPF's real WPF assemblies from the checkout's `artifacts/bin`. That covers the visual content, the attached-property layout hints, nested selection bounds and the page composer's transform stacking (single page, N-up tiles, poster tiles, read back from the `DrawingGroup` tree and compared with Core's `GetContentTransform`/`GetSourceTransform`; mutation-checked against the N-up bug) on real WPF, plus the PDF writer on its own.
- `CreateXps` runs end to end on real LibreWPF (the test opens the package and finds the `.fdoc`/`.fpage` parts): ReachFramework's `XpsDocument.CreateXpsDocumentWriter` now gets its `XpsDocumentWriter` from LibreWPF's managed `System.Printing`. A second test shows the writer's behaviour (single-shot, a print ticket is refused with `PlatformNotSupportedException`); it lives here because only this harness can run real WPF. The probe first calls `ProGpuWpfNativeMediaServices.Initialize()` (LibreWPF's portable media backend, which registers the geometry/text/document services).
- One path is still blocked by a gap in LibreWPF itself (its test is skipped with the reason): `WpfRenderService.RenderBitmaps`/`CreatePdf` need `RenderTargetBitmap`, which still calls the native `wpfgfx_cor3` (`MILFactory2.CreateFactory`) that does not exist on macOS/Linux, even after the portable media services are initialized; it needs a managed implementation over ProGPU.
- None of these test projects is in `PrintingTool.sln` (they need a LibreWPF checkout).
