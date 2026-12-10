---
title: "Console Sample"
---

# Console Sample

`samples/ConsolePrint` is a console app that creates documents and prints them on Windows, macOS and Linux. Run it from the
repository root:

```bash
dotnet run --project samples/ConsolePrint -- list
dotnet run --project samples/ConsolePrint -- export demo.pdf
dotnet run --project samples/ConsolePrint -- export notes.pdf notes.txt
```

`list` shows the printers, with an asterisk at the default one. `export` writes a demo report or a text file as PDF, or as XPS when
the name ends in `.xps`.

These commands send a job to a printer:

```bash
dotnet run --project samples/ConsolePrint -- print notes.txt
dotnet run --project samples/ConsolePrint -- print orders.pdf office
```

Without a printer name they use the default printer. Printing a finished PDF works on Linux and macOS only.

The [source code](https://github.com/lextudio/PrintingTools/blob/openavalon/samples/ConsolePrint/Program.cs) shows how to choose
the adapter, build a report, follow a job and submit a finished PDF.

## Related

- [Quickstart Headless](../getting-started/quickstart-headless.md)
- [Troubleshooting](troubleshooting.md)
