---
title: "Package Selection and Assemblies"
---

# Package Selection and Assemblies

| Package | Assembly and namespace |
| --- | --- |
| `LeXtudio.PrintingTools.Core` | `PrintingTools.Core` |
| `LeXtudio.PrintingTools.Documents` | `PrintingTools.Documents` |
| `LeXtudio.PrintingTools.Cups` | `PrintingTools.Cups` |
| `LeXtudio.PrintingTools.Windows` | `PrintingTools.Windows` |

Every package brings in `LeXtudio.PrintingTools.Core`. The packages are on GitHub Packages, not on nuget.org; see
[Installation](../getting-started/installation.md).

| Scenario | Packages |
| --- | --- |
| Create PDF or XPS files | Documents |
| Create and print documents on Linux or macOS | Documents and Cups |
| Create and print documents on Windows | Documents and Windows |
| Create and print documents on all systems | Documents, Cups and Windows |
| Print finished PDF files on Linux or macOS | Cups |
| Use your own content and renderer | Core and the adapters |

All packages can be referenced on every system. An adapter factory returns null where its adapter does not work.

## Related

- [Overview](../getting-started/overview.md)
- [Release and Packaging](../advanced/release-and-packaging.md)
