---
title: "macOS"
---

# macOS

macOS prints through CUPS, so it uses the same package as Linux: `PrintingTools.Cups`. The [Linux](linux.md) page describes the
connection, the default printer and what is sent. This page lists what differs.

- macOS starts the CUPS server on demand when an app connects through its domain socket. The adapter does this, so the server does
  not need to run before.
- There is no print panel, page setup panel or native preview.
- Sandboxed apps have not been tested.

## Verification

CI prints on macOS through the real CUPS server to a virtual printer that accepts only PDF. No physical printer has been tested yet.

## Related

- [Linux](linux.md)
- [Support Matrix](support-matrix.md)
