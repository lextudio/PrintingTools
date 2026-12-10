---
title: "Namespaces: Adapters"
---

# Namespaces: Adapters

## PrintingTools.Cups

- <xref:PrintingTools.Cups.CupsPrintAdapterFactory>: creates the adapter on Linux and macOS
- <xref:PrintingTools.Cups.CupsPrintAdapter>: printing, finished PDF documents, and jobs

## PrintingTools.Cups.Ipp

- <xref:PrintingTools.Cups.Ipp.IppClient>: the connection to a CUPS server
- <xref:PrintingTools.Cups.Ipp.IppException>: a request that the server refused

## PrintingTools.Windows

- <xref:PrintingTools.Windows.Win32PrintAdapterFactory>: creates the adapter on Windows. The adapter itself is internal; use it through
  the interfaces of `PrintingTools.Core`.

## Related

- [Windows](../platforms/windows.md)
- [macOS](../platforms/macos.md)
- [Linux](../platforms/linux.md)
