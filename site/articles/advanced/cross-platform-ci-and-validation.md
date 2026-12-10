---
title: "Cross-Platform CI and Validation"
---

# Cross-Platform CI and Validation

## Workflows

| Workflow | Runs | Purpose |
| --- | --- | --- |
| `ci.yml` | On every push and pull request | Builds and tests on Ubuntu and Windows, builds this site, and packs the packages |
| `release.yml` | On `v*` tags, or manually | Builds, tests and packs, publishes to GitHub Packages, and attaches the packages to the GitHub release of a tag |
| `docs.yml` | Manually | Publishes this site to GitHub Pages |

## Tests that print

Most tests use fakes and need no printer. Four use the real print system, and CI fails when they cannot run:

| System | Test | Printer |
| --- | --- | --- |
| Ubuntu | `RealCupsTests` | `ippeveprinter`, a virtual printer that accepts only PDF |
| Windows | `WindowsConvertsTheXpsForTheDriver`, `PrintsWithTheRequestedPaperAndReportsTheEnd`, `ListsAndCancelsAJobInTheRealQueue` | Microsoft Print to PDF |

CI does not run on macOS. The tests run on a maintainer's Mac instead, where `RealCupsTests` is skipped.

On a developer's computer they are skipped when their printer is missing. The script that creates the CUPS printer,
`.github/scripts/setup-cups-printer.sh`, changes the CUPS configuration and the default printer. Do not run it on a computer you use.

## Run the tests

```bash
dotnet test tests/PrintingTools.Core.Tests
dotnet test tests/PrintingTools.Documents.Tests
dotnet test tests/PrintingTools.Cups.Tests
dotnet test tests/PrintingTools.Windows.Tests
```

The CUPS tests can take about three minutes on a Mac. The WPF tests need a LibreWPF checkout and do not run in CI.

## Not covered

- Physical printers.
- The conversion to printer languages other than PDF.
- The look of XPS files in a viewer. Their structure is tested.

## Related

- [Release and Packaging](release-and-packaging.md)
- [Lunet Docs Pipeline](../reference/lunet-docs-pipeline.md)
