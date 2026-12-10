---
title: "Support Matrix"
---

# Support Matrix

| | Windows | macOS | Linux |
| --- | --- | --- | --- |
| Package | `LeXtudio.PrintingTools.Windows` | `LeXtudio.PrintingTools.Cups` | `LeXtudio.PrintingTools.Cups` |
| Print system | Spooler and XPS Print API | CUPS over IPP | CUPS over IPP |
| List printers | Yes | Yes | Yes |
| Capabilities | Yes | Yes | Yes |
| Print documents | Yes | Yes | Yes |
| Copies, duplex, colour, paper | Yes | Yes | Yes |
| Submit a finished document | XPS | PDF | PDF |
| Follow a job | Up to a minute | Yes | Yes |
| List and cancel jobs | No | Yes | Yes |
| Print dialog | Yes, not tested | No | No |
| Create PDF and XPS files | Yes | Yes | Yes |
| Tested in CI with | Microsoft Print to PDF | A virtual IPP printer | A virtual IPP printer |

No physical printer has been tested yet on any system.

N-up, booklet and poster layouts work the same everywhere, because the library arranges the pages itself.

## Related

- [Windows](windows.md)
- [macOS](macos.md)
- [Linux](linux.md)
