---
title: "Overview"
---

# Overview

PrintingTools is a printing library for .NET 10 that does not depend on a UI framework. Console apps, services and desktop
apps use the same API to find printers, lay out pages, create PDF and XPS files, and print on Windows, macOS and Linux.

This site describes the [lextudio fork](https://github.com/lextudio/PrintingTools). The
[original project](https://github.com/wieslawsoltes/PrintingTools) is built on Avalonia and has a different API.

## What it does

- Lays out text, tables and images and writes vector PDF and XPS files, with <xref:PrintingTools.Documents.ReportDocument>.
- Finds printers and reads what they can do, with <xref:PrintingTools.Core.IPrintManager>.
- Prints through CUPS on Linux and macOS, and through the XPS Print API on Windows.
- Arranges pages as N-up sheets, booklets and posters.
- Reports how a job ends, and lists and cancels jobs on CUPS.

## What it does not do

- It has no preview window and no page setup dialog. Windows shows its own print dialog on request; CUPS has none.
- `PrintingTools.Documents` does not shape text, so Arabic, Hebrew, Indic scripts and Thai do not print correctly.
- `PrintingTools.Documents` does not create bitmaps. Show the PDF instead.

The [support matrix](../platforms/support-matrix.md) lists the limits of each system.

## How printing works

1. Create a document, for example with `ReportDocument`.
2. Choose the adapter and the renderer once, with <xref:PrintingTools.Core.PrintServiceRegistry>.
3. Turn the document into a <xref:PrintingTools.Core.PrintRequest> and ask the manager for a session.
4. Call `PrintAsync`.

To create a file, only the first step is needed: `ReportDocument` has `ToPdf()` and `ToXps()`.

## Read next

- [Installation](installation.md)
- [Quickstart Headless](quickstart-headless.md)
- [Architecture and Service Model](../concepts/architecture-and-service-model.md)
