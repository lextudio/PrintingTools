---
title: "Windows"
---

# Windows

`PrintingTools.Windows` finds printers through the Windows spooler and prints XPS through the XPS Print API. Windows converts the XPS
for the driver, so printers that do not understand XPS work too.

## What works

- Listing printers, finding the default one, and reading their papers, duplex, colour and copies from the driver.
- Printing documents with the copies, duplex, colour, paper and orientation of the ticket. `ColorMode.Auto` leaves the colour to the
  printer's own settings.
- Following the job for up to a minute. A job that leaves the queue without an error is reported as `Completed`.
- Listing, reading and cancelling jobs through <xref:PrintingTools.Core.IPrintJobAdapter>. A call that the spooler refuses throws
  `Win32Exception`.
- The print dialog of Windows, when `PrintOptions.ShowPrintDialog` is true. The user can change the printer, the page range, copies,
  duplex and colour. The paper and the orientation stay as the document has them. The dialog has not been tested yet.
- Submitting a finished XPS document through <xref:PrintingTools.Core.IPrintDocumentSubmitter>, with the format
  `application/vnd.ms-package.xps-document`.

## Limits

- A finished PDF is refused, because Windows does not convert PDF for printers.
- The spooler decides whether a printer is online, and may not notice for a while that one was switched off.
- The spooler normally forgets a job when it has been printed, so `GetJobAsync` returns null for it, and `includeCompleted` rarely adds
  any.
- A job that cannot be submitted raises `Failed` on `JobStatusChanged`; `PrintAsync` does not throw.

## Verification

CI prints through the real spooler to Microsoft Print to PDF, follows the job to its end, and checks the paper size of the PDF. It
also lists and cancels a job in the real queue. The printer has no duplex, so duplex is tested only up to the print ticket. No
physical printer has been tested yet.

## Related

- [Troubleshooting](../guides/troubleshooting.md)
- [Support Matrix](support-matrix.md)
