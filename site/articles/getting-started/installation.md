---
title: "Installation"
---

# Installation

This page describes the [lextudio fork](https://github.com/lextudio/PrintingTools), whose packages do not depend on a UI
framework.

## Choose the packages

| Package | Use it to |
| --- | --- |
| `LeXtudio.PrintingTools.Core` | Work with documents, pagination, print sessions and tickets. The other packages bring it in. |
| `LeXtudio.PrintingTools.Documents` | Lay out text, tables and images, and create PDF and XPS files. |
| `LeXtudio.PrintingTools.Cups` | Print on Linux and macOS. |
| `LeXtudio.PrintingTools.Windows` | Print on Windows. |

Assemblies and namespaces have no `LeXtudio.` prefix: the code still says `using PrintingTools.Core;`.

`PrintingTools.Wpf` is available from source only and needs a LibreWPF checkout; see the repository's README.

## Requirements

| System | Needs |
| --- | --- |
| All | .NET 10 |
| Linux | A CUPS server to print. Creating files needs none. Documents need at least one installed font, or fonts that the app ships. |
| macOS | Nothing else; CUPS is part of the system. |
| Windows | The print spooler service, which is part of the system. |

No native libraries or command-line tools are needed on any system.

## Get the packages

The fork's packages are not on nuget.org yet. `PrintingTools.Core` and `PrintingTools.Windows` there come from the upstream
project and do not work with the code on this site.

Clone the fork's `openavalon` branch:

```bash
git clone --branch openavalon https://github.com/lextudio/PrintingTools.git
```

Then reference the projects from your app:

```bash
dotnet add reference ../PrintingTools/src/PrintingTools.Documents
dotnet add reference ../PrintingTools/src/PrintingTools.Cups
```

Or build packages for a local NuGet source:

```bash
dotnet pack PrintingTools/PrintingTool.sln -c Release -o packages
```

## Next

Continue with the [headless quickstart](quickstart-headless.md).
