# PrintingTools (lextudio fork)

UI-neutral .NET 10 printing: documents, pagination, print sessions, and adapters for CUPS and Windows. [README.md](README.md)
describes the packages and [PORTING.md](PORTING.md) what has been verified and what is missing. LibreWPF consumes this
repository as the submodule `external/PrintingTools`.

## Branches

- Work ships from `openavalon`, the default branch. `main` mirrors upstream (`wieslawsoltes/PrintingTools`) and has none of the fork's code or
  documentation.
- Push only when the user explicitly asks. Every push runs CI; a `v*` tag also publishes the packages and creates a GitHub
  release.
- `release.yml` publishes to GitHub Packages. Run it only when the user explicitly asks, with a version that was never published.
  Nothing is on nuget.org yet. Package ids are `LeXtudio.PrintingTools.*`, because the `PrintingTools.*` ids there belong to
  upstream. Projects, assemblies and namespaces keep the name `PrintingTools.*`.

## Layers

- `Core` has no UI framework and does not draw. Pagination results (N-up sheets, poster tiles, blank pages) are data that an
  `IPrintRenderService` draws.
- `Cups`, `Windows` and `Documents` reference only `Core`. Do not add a UI framework or a native library to any of them.
- `Wpf` references LibreWPF and is not in `PrintingTool.sln`, so that the solution builds without a LibreWPF checkout.
- A new page content type in `Core` needs handling in both renderers: `PageComposer` (Documents) and `WpfPageComposer` (Wpf).

## Build and test

```bash
dotnet build PrintingTool.sln -c Release
dotnet test tests/PrintingTools.Core.Tests
dotnet test tests/PrintingTools.Documents.Tests
dotnet test tests/PrintingTools.Cups.Tests
dotnet test tests/PrintingTools.Windows.Tests
```

- The build has no warnings; keep it so.
- The CUPS tests can take about three minutes on a Mac. That is not a hang.
- The WPF tests need a built LibreWPF checkout: `dotnet test tests/PrintingTools.Wpf.Tests -p:LibreWpfRoot=/path/to/LibreWPF/`.
- CI does not run on macOS. Run the build and all four test projects on a Mac before pushing a change to `src/` or `tests/`.
- `RealCupsTests` and the `PdfPrinterFact` tests (Windows) print for real. They are skipped locally without their printer and
  required in CI. A change to how jobs are sent is verified only when they pass there, because the fake CUPS server accepts
  requests that a real one handles differently.
- Never run `.github/scripts/setup-cups-printer.sh` on a workstation: it changes the CUPS configuration and the default printer.
- Do not send jobs to a user's printer without asking.

## When something changes

- A new project goes into `PrintingTool.sln`, and a package or test project also into the lists in `.github/workflows/ci.yml` and
  `.github/workflows/release.yml`, and into the README.
- Record behaviour that users notice in [CHANGELOG.md](CHANGELOG.md), and update the state in README.md and PORTING.md when
  something gets verified or a gap closes.
- `site/` documents this fork: update its articles when behaviour or public API changes, and build it with `./build-docs.sh`, which
  warns about links to types that do not exist.
- `docs/` is an archive from upstream's Avalonia version: do not take current behaviour or APIs from it, and do not update it.
- Comments and documentation are in English.
