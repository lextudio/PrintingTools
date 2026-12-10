---
title: "Release and Packaging"
---

# Release and Packaging

## Packages

- `LeXtudio.PrintingTools.Core`
- `LeXtudio.PrintingTools.Cups`
- `LeXtudio.PrintingTools.Documents`
- `LeXtudio.PrintingTools.Windows`

`PrintingTools.Wpf` is not packed, because it compiles against a LibreWPF checkout.

The package ids start with `LeXtudio.` because `PrintingTools.Core` and `PrintingTools.Windows` on nuget.org belong to the original
project. Assemblies and namespaces have no prefix.

The common metadata and the version are in `Directory.Build.props`. Each package contains the README and the license, and has a
symbol package.

## Release

Pushing a tag such as `v0.1.0` runs `release.yml`. It takes the version from the tag, runs the tests, and attaches the packages to the
GitHub release. It does not publish to nuget.org.

## Build the packages locally

```bash
dotnet pack PrintingTool.sln -c Release -o packages
```

## Related

- [Package Selection and Assemblies](../reference/package-selection-and-assemblies.md)
- [Cross-Platform CI and Validation](cross-platform-ci-and-validation.md)
