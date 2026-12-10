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

`release.yml` runs the tests, packs the packages and publishes them to GitHub Packages. There are two ways to start it:

- Push a tag such as `v0.1.0`. The version comes from the tag, and the packages are also attached to a GitHub release.
- Run it by hand in GitHub Actions and enter the version. This creates no tag and no release.

Use a new version every time: packages that are already published are skipped, not replaced. Symbol packages are not published,
because GitHub Packages has no symbol server. Nothing is published to nuget.org.

## Build the packages locally

```bash
dotnet pack PrintingTool.sln -c Release -o packages
```

## Related

- [Package Selection and Assemblies](../reference/package-selection-and-assemblies.md)
- [Cross-Platform CI and Validation](cross-platform-ci-and-validation.md)
