# Changelog

Changes in the lextudio fork that users notice, compared with upstream `0.1.0-alpha.1`. The packages are
pre-releases on GitHub Packages.

## 0.1.0-alpha.2 - 2026-12-10

### Added

- `PrintingTools.Documents`: lays out text, tables and images and writes PDF and XPS without a UI framework, for console apps,
  services and containers. `samples/ConsolePrint` shows how to use it.
- `PrintingTools.Cups`: prints on Linux and macOS over IPP, without native code or command-line tools. It connects through the
  CUPS domain socket and then TCP, and honours the user's default printer.
- `PrintingTools.Wpf`: WPF content and rendering on LibreWPF, from source only.
- `IPrintDocumentSubmitter` sends a finished document: PDF with CUPS, XPS on Windows.
- `IPrintJobAdapter` lists, reads and cancels CUPS jobs.

### Changed

- The NuGet package ids start with `LeXtudio.`, for example `LeXtudio.PrintingTools.Core`. Assemblies and namespaces are still named
  `PrintingTools.*`.
- `PrintingTools.Core` is independent of UI frameworks and no longer draws. Content implements `IPrintContent`, and rendering comes
  from an `IPrintRenderService`.
- `PrintingToolsOptions.AdapterFactory` must be set; adapters are no longer found automatically.
- `PrintOptions.PosterTileCount` is the most sheets a poster may use for one page. Posters use square grids, so 6 now gives 4
  sheets, and less than 4 prints the page at its normal size.
- Windows printing uses the XPS Print API instead of sending XPS to the queue as RAW data, so printers that do not understand XPS
  work too.

### Fixed

- Posters left out part of the page and stretched it.
- Windows:
  - Copies, duplex, colour, paper and orientation reach the printer. They were ignored.
  - Reading the capabilities of a printer could open the driver's settings window. The list of papers, duplex and the number of
    copies now come from the driver instead of a fixed list and the current settings.
  - `PrintAsync` returns when the job is submitted. It could block for up to a minute.
  - Job events use the real status of the job, and a job that leaves the queue is reported as completed.
  - A printer chosen with `PrintOptions.PrinterName` is also the one whose capabilities are used.
  - Printers that are not shared are listed, and the default printer is found among them. Only shared printers were.
  - The adapter lists, reads and cancels jobs through `IPrintJobAdapter`, like the CUPS adapter.
  - `PrinterInfo.IsOnline` is false for a printer that is offline or paused. It was always true.
  - N-up, booklet and poster jobs no longer change the user's settings of the printer while they print.

### Removed

- The Avalonia packages `PrintingTools` and `PrintingTools.UI`, and their samples.
- `PrintingTools.Linux` and `PrintingTools.MacOS`, replaced by `PrintingTools.Cups`.
