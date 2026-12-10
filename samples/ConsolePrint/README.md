# ConsolePrint

A console app that creates documents and prints them with no UI framework. It uses `PrintingTools.Documents` for layout, and
`PrintingTools.Cups` (Linux, macOS) or `PrintingTools.Windows` to print.

Run the commands from the repository root. They need the .NET 10 SDK.

## List the printers

```bash
dotnet run --project samples/ConsolePrint -- list
```

An asterisk marks the default printer. The first name is the queue, the one in brackets is the display name; `print` accepts
either.

## Create a file

```bash
dotnet run --project samples/ConsolePrint -- export demo.pdf
dotnet run --project samples/ConsolePrint -- export notes.pdf notes.txt
```

The first command writes a demo report with English and Chinese text and a table, the second a text file in a fixed-width font.
An output name ending in `.xps` creates an XPS file instead. No printer is needed.

## Print

These commands send a job to a printer.

```bash
dotnet run --project samples/ConsolePrint -- print
dotnet run --project samples/ConsolePrint -- print notes.txt
dotnet run --project samples/ConsolePrint -- print notes.txt office
dotnet run --project samples/ConsolePrint -- print orders.pdf office
```

- Without a file it prints the demo report, and without a printer name it uses the default printer.
- A PDF file goes to the printer as it is. This works on Linux and macOS only, because Windows does not convert PDF for printers.
- The app follows the job for up to a minute. It exits with 1 when the job fails or is cancelled.

## Where to look in the code

[Program.cs](Program.cs) shows how to choose the adapter for the system, build a `ReportDocument`, print it, follow the job and
submit a finished PDF. The
[headless quickstart](../../site/articles/getting-started/quickstart-headless.md) explains these steps and the fonts.
