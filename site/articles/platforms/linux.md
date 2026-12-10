---
title: "Linux"
---

# Linux

`PrintingTools.Cups` sends print jobs to a CUPS server over IPP. It needs no native libraries and no commands such as `lp`.

## Connection

The adapter connects through the domain socket of the local server, and falls back to TCP on `localhost:631`. `CUPS_SERVER` selects
another server or socket, as it does for the CUPS commands. An app can also choose the server itself:

```csharp
using PrintingTools.Cups;
using PrintingTools.Cups.Ipp;

var client = new IppClient(new Uri("http://print-server:631/"));
var adapter = new CupsPrintAdapterFactory(renderer, client).CreateAdapter();
```

## Default printer

The adapter uses the first of these that exists: `LPDEST`, `PRINTER`, the user's `~/.cups/lpoptions`, `/etc/cups/lpoptions`, the
default of the server.

## What is sent

- The document is always a PDF. The queue must accept `application/pdf`.
- Copies, duplex, orientation, colour mode and paper come from the ticket.
- A finished PDF can be submitted unchanged through <xref:PrintingTools.Core.IPrintDocumentSubmitter>.

There is no print dialog: `PrintOptions.ShowPrintDialog` has no effect on printing.

## Containers

Creating files needs no CUPS, only fonts. To print, let the container reach a CUPS server, through `CUPS_SERVER` or by mounting the
server's socket.

## Verification

CI prints on Ubuntu through the real CUPS server to a virtual printer that accepts only PDF, and checks the text that arrives. No
physical printer has been tested yet.

## Related

- [macOS](macos.md)
- [Support Matrix](support-matrix.md)
