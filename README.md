# PrintingTools (lextudio fork)

> **This is the `lextudio` fork of [PrintingTools](https://github.com/wieslawsoltes/PrintingTools), and this README
> describes only this fork.** Upstream's Avalonia-based package set no longer exists here: the core is now
> UI-framework neutral, Linux/macOS go through a managed CUPS/IPP adapter, and WPF (built against
> [LibreWPF](https://github.com/lextudio/LibreWPF)) replaces Avalonia. Upstream's README is in the git history and on
> the `upstream/main` branch.

PrintingTools is a .NET printing layer for applications that need printer discovery, capability inspection, page
pagination (standard, N-up, booklet, poster), preview rendering, job submission, and XPS/PDF export behind one
API.

The fork exists so that a UI framework supplies only content and rendering, while everything else — pagination,
tickets, sessions, adapters — stays framework-neutral and reusable. LibreWPF's `System.Printing` builds on it.

Layer-by-layer progress, removed pieces, and known gaps:
[PORTING.md](https://github.com/lextudio/PrintingTools/blob/openavalon/PORTING.md).

## What is in this fork

| Component | UI framework | State |
| --- | --- | --- |
| `PrintingTools.Core` | none | Tested. No Avalonia or Skia reference: geometry, content model (`IPrintContent`), pagination, preview model, ticket/capability/option models, diagnostics, and the `IPrintRenderService` hook that the UI layer implements. |
| `PrintingTools.Cups` | none | Tested against an in-process fake CUPS server, and in CI through the real CUPS of Linux to a virtual printer. macOS is tested on a Mac, without that printer. Managed IPP/1.1 client (no libcups); submits `application/pdf` through Validate-Job + Print-Job and lists, follows and cancels jobs. Covers Linux and macOS. |
| `PrintingTools.Documents` | none | Tested. Lays out text, tables and images (`ReportDocument`) and renders them (`DocumentRenderService`) as vector PDF and XPS with embedded font subsets. For console apps, services and containers. |
| `PrintingTools.Windows` | none | Tested in CI through the real Windows spooler to Microsoft Print to PDF. Win32 queue discovery, capability inspection, submission through the XPS Print API, and following, listing and cancelling jobs; copies, duplex, colour and paper go along as a print ticket; rendering arrives as an injected `IPrintRenderService`. |
| `PrintingTools.Wpf` | WPF (LibreWPF) | Tested against a LibreWPF checkout, outside CI. `WpfVisualContent`, `PrintLayout` attached properties, and `WpfRenderService` (bitmaps, XPS, raster PDF). Page setup and preview dialogs are not written yet. |

The NuGet package ids are these names with the prefix `LeXtudio.`, for example `LeXtudio.PrintingTools.Core`, because the
`PrintingTools.*` ids on nuget.org belong to upstream. Assemblies and namespaces keep the names in the table. The packages
are on [GitHub Packages](https://github.com/orgs/lextudio/packages?repo_name=PrintingTools), which needs a GitHub token even for public
packages, and not on nuget.org yet.

Nothing has been checked on a physical printer yet.

There is no automatic adapter discovery any more: `PrintingToolsOptions.AdapterFactory` must be set, otherwise the
registry resolves an adapter that reports every operation as unsupported.

## Differences from upstream

- `PrintingTools.Core` no longer draws: visual-tree content is opaque, and pagination output (N-up sheets, poster
  tiles, blank pages) is data that a renderer interprets.
- `IPrintRenderService` has one shape for all output — `RenderBitmaps`, `CreateXps`, `CreatePdf` — replacing the
  Skia exporters and `IVectorPageRenderer`.
- `PrintingTools.Linux` and `PrintingTools.MacOS` are removed; `PrintingTools.Cups` replaces them.
- Removed: `src/PrintingTools.UI`, the `PrintingTools` Avalonia bootstrapper, all of `samples/` (the Avalonia sample and the platform harnesses),
  `tests/PrintingTools.Tests`, and the vendored `exten/Avalonia` and `exten/wpf` submodules.
- Added: `src/PrintingTools.Wpf`, `src/PrintingTools.Documents`, `samples/ConsolePrint`, and their tests.

`site/` documents this fork and is deployed manually. `docs/` is an archive of upstream's design notes and is not updated.

## Repository layout

| Path | Contents |
| --- | --- |
| `src/PrintingTools.Core` | Framework-neutral pipeline described above. |
| `src/PrintingTools.Cups` | CUPS/IPP adapter and IPP codec, with `CupsPrintAdapterFactory`. |
| `src/PrintingTools.Documents` | Documents, layout, and PDF/XPS writers without a UI framework. |
| `src/PrintingTools.Windows` | Win32 adapter, with `Win32PrintAdapterFactory`. |
| `src/PrintingTools.Wpf` | WPF content, composer, and render service. Not packable yet. |
| `samples/ConsolePrint` | Console app that lists printers, exports, and prints. |
| `tests/` | xUnit suites for Core, Cups, Documents, Windows, and the WPF PDF writer. |
| `site/` | The Lunet documentation site. |
| `docs/` | Archive of upstream's design notes. |

## Building

Requires the .NET 10 SDK (`global.json` rolls forward from 10.0.100).

```bash
dotnet build PrintingTool.sln -c Release
```

The solution contains Core, Cups, Documents, Windows, their test projects, and the console sample. It deliberately leaves out the WPF layer, which
needs a LibreWPF checkout (`LibreWpfRoot`).

```bash
dotnet test tests/PrintingTools.Core.Tests
dotnet test tests/PrintingTools.Cups.Tests
dotnet test tests/PrintingTools.Documents.Tests
```

`PrintingTools.Windows.Tests` runs everywhere, but only checks the platform-independent paths outside Windows. Four tests use
a real print queue and are reported as skipped when their printer is missing: three need Windows with Microsoft Print to PDF, the
other a virtual CUPS printer that only CI sets up.

### The WPF layer needs a LibreWPF checkout

`PrintingTools.Wpf` references LibreWPF's assemblies and `ProGPU.Wpf.Interop` at project level, never through
NuGet packages. Point `LibreWpfRoot` at a LibreWPF checkout whose `artifacts/ref` reference assemblies are already
built. When this repository sits at `external/PrintingTools` inside that checkout, the default (four levels up)
finds it.

```bash
dotnet build src/PrintingTools.Wpf/PrintingTools.Wpf.csproj -p:LibreWpfRoot=/path/to/LibreWPF/
dotnet test tests/PrintingTools.Wpf.Tests -p:LibreWpfRoot=/path/to/LibreWPF/
```

The WPF tests load LibreWPF's runtime assemblies from that checkout's `artifacts/bin` into an isolated load context, and
the bitmap and PDF tests need a GPU device. PORTING.md lists what they cover.

### Continuous integration

[`ci.yml`](https://github.com/lextudio/PrintingTools/blob/openavalon/.github/workflows/ci.yml) runs on pushes to any
branch, on pull requests, and on demand:

- restores and builds `PrintingTool.sln`, then runs the Core, CUPS, Documents, and Windows test projects on Ubuntu and
  Windows; macOS is tested on a maintainer's Mac;
- prints a document through each system's own print service: to `ippeveprinter` behind CUPS on Ubuntu, and to
  Microsoft Print to PDF on Windows;
- builds the Lunet documentation site from `site/`;
- packs `LeXtudio.PrintingTools.Core`, `LeXtudio.PrintingTools.Cups`, `LeXtudio.PrintingTools.Documents`, and
  `LeXtudio.PrintingTools.Windows`, and checks each package carries this README and the license.

The WPF layer is not built there: it needs a LibreWPF checkout with `artifacts/ref`, so it stays a local, opt-in
build until a runner can provision one.

[`release.yml`](https://github.com/lextudio/PrintingTools/blob/openavalon/.github/workflows/release.yml) runs for `v*`
tags and on demand: it builds, tests, packs the same four projects and publishes them to GitHub Packages. A tag
gives the version and also gets a GitHub release with the packages; a manual run asks for the version. It does not publish to
nuget.org.

## Using it

### From a console app

`PrintingTools.Documents` needs no UI framework:

```csharp
using PrintingTools.Core;
using PrintingTools.Cups;
using PrintingTools.Documents;

var report = new ReportDocument(new ReportOptions { Paper = CommonPageMediaSizes.A4, Footer = "{page} / {pages}" })
    .AddHeading("Orders")
    .AddTable([new("Product", 3), new("Quantity", 1, HorizontalAlignment.Right)], [["Paper", "12"], ["Toner", "2"]]);

File.WriteAllBytes("orders.pdf", report.ToPdf());

var renderer = new DocumentRenderService();
PrintServiceRegistry.Configure(new PrintingToolsOptions
{
    RenderService = renderer,
    AdapterFactory = () => new CupsPrintAdapterFactory(renderer).CreateAdapter()!,
});
var manager = PrintServiceRegistry.EnsureManager();
await manager.PrintAsync(await manager.RequestSessionAsync(report.CreatePrintRequest()));
```

Text is not shaped, so Arabic, Hebrew, Indic scripts and Thai do not print correctly, and there are no bitmap
previews. See the
[headless quickstart](https://github.com/lextudio/PrintingTools/blob/openavalon/site/articles/getting-started/quickstart-headless.md)
for fonts, printing existing PDF files, and the sample.

### Wire the services

```csharp
using PrintingTools.Core;
using PrintingTools.Core.Rendering;
using PrintingTools.Cups;

// Your UI layer supplies the renderer; Core and the adapters do not draw.
IPrintRenderService renderer = CreateRenderer();

PrintServiceRegistry.Configure(new PrintingToolsOptions
{
    RenderService = renderer,
    AdapterFactory = () => new CupsPrintAdapterFactory(renderer).CreateAdapter()!,
});

var manager = PrintServiceRegistry.EnsureManager();
```

`CreateRenderer()` stands for your implementation of `IPrintRenderService`. `DocumentRenderService` draws
`ReportDocument` pages, and the WPF layer in this repository draws visuals (see below).
On Windows, use `new Win32PrintAdapterFactory(renderer)` as the factory. Printer discovery and capability
inspection work without a renderer; submission and export do not.

### WPF content and renderer (source checkout only)

`PrintingTools.Wpf` is built from this repository against LibreWPF and is not published as a package yet, so the
following applies to a checkout with `LibreWpfRoot` set:

```csharp
using PrintingTools.Wpf;

var renderer = new WpfRenderService();
var content = new WpfVisualContent(panel);
var document = PrintDocument.FromContent(content);
```

`PrintLayout` attached properties refine a visual before it is captured: `IsPrintable`, `IsPageBreakAfter`,
`Scale`, `Margins`, and `SelectionBounds` (selection-only printing, in the visual's own coordinates). The
properties on the root visual become the content's `LayoutHints` and override the page settings passed to
`FromContent`.

### Print or preview

```csharp
var session = await manager.RequestSessionAsync(new PrintRequest(document)
{
    Options = new PrintOptions { ShowPrintDialog = true },
    Description = "Quarterly report",
});

var preview = await manager.CreatePreviewAsync(session);
await manager.PrintAsync(session);
```

Pagination options (`LayoutKind`: standard, N-up, booklet, poster; page range; margins; orientation) travel in
`PrintOptions`/`PrintTicketModel`, and adapters negotiate them against `PrintCapabilities`.

`PosterTileCount` is the most sheets a poster may use for one page. Only square grids keep the page's proportions, so 4 to 8
gives 4 sheets, 9 to 15 gives 9, and less than 4 prints the page at its normal size.

### Export without a printer

```csharp
using PrintingTools.Core.Pagination;

var pages = DefaultPrintPaginator.Instance.Paginate(document, session.Options);
File.WriteAllBytes("out.xps", renderer.CreateXps(pages));
File.WriteAllBytes("out.pdf", renderer.CreatePdf(pages));
```

`CreatePdf` turns the pages into a PDF (the WPF renderer writes a raster PDF, one image per page at
`WpfRenderService.PdfDpi`, 200 DPI by default); a vector PDF writer is future work. `CreateXps` returns an XPS
package through `XpsDocument`.

## Documentation

- [CHANGELOG.md](https://github.com/lextudio/PrintingTools/blob/openavalon/CHANGELOG.md) — what changed in this fork.
- [samples/ConsolePrint](https://github.com/lextudio/PrintingTools/tree/openavalon/samples/ConsolePrint) — the console sample.
- [PORTING.md](https://github.com/lextudio/PrintingTools/blob/openavalon/PORTING.md) — layers, removed pieces, and what
  has actually been verified.
- [site/](https://github.com/lextudio/PrintingTools/tree/openavalon/site/articles) — the documentation site: concepts, guides,
  platforms and reference. Build it locally with `./build-docs.sh` and `./serve-docs.sh`.
- [docs/](https://github.com/lextudio/PrintingTools/tree/openavalon/docs) — design notes from upstream's Avalonia version, kept as
  an archive.

## Upstream and license

Upstream project: [wieslawsoltes/PrintingTools](https://github.com/wieslawsoltes/PrintingTools).

MIT, see [LICENSE](https://github.com/lextudio/PrintingTools/blob/openavalon/LICENSE).

- Copyright © 2025 Wiesław Šoltés (the original project)
- Copyright © 2026 LeXtudio Inc. (this fork)

## Acknowledgments

Development of this fork is supported by Anthropic through the [Claude for Open Source](https://claude.com/contact-sales/claude-for-oss) program.
