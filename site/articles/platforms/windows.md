---
title: "Windows"
---

# Windows

`PrintingTools.Windows` finds printers through the Windows spooler and prints XPS through the XPS Print API. Windows converts the XPS
for the driver, so printers that do not understand XPS work too.

## What works

- Listing printers, and finding the default one.
- Printing documents, and following the job for up to a minute.
- The print dialog of Windows, when `PrintOptions.ShowPrintDialog` is true.
- Submitting a finished XPS document through <xref:PrintingTools.Core.IPrintDocumentSubmitter>, with the format
  `application/vnd.ms-package.xps-document`.

## Limits

- Copies, duplex, colour and paper from the ticket or the dialog are not sent. The printer uses its own settings.
- A finished PDF is refused, because Windows does not convert PDF for printers.
- Capabilities are approximate: the paper sizes are a fixed list, and duplex and colour reflect the current settings of the printer.
- Every printer is reported as online.
- Jobs cannot be listed or cancelled.
- A job that cannot be submitted raises `Failed` on `JobStatusChanged`; `PrintAsync` does not throw.
- A printer selected through `PrintOptions.PrinterName` gets the job, but `session.Printer` and the capabilities are those of the
  default printer. Use `PrintRequest.PreferredPrinterId` instead.

## Verification

CI prints through the real spooler to Microsoft Print to PDF and checks that a PDF comes out. No physical printer has been tested
yet.

## Related

- [Troubleshooting](../guides/troubleshooting.md)
- [Support Matrix](support-matrix.md)
