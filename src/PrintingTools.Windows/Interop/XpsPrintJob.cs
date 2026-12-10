using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace PrintingTools.Windows.Interop;

/// <summary>
/// Sends an XPS package through the XPS Print API. Unlike writing the package to the queue as RAW data, this works for every
/// driver: Windows converts the document for printers that do not understand XPS.
/// </summary>
[SupportedOSPlatform("windows")]
internal static class XpsPrintJob
{
    private const int Completed = 1;
    private const int Cancelled = 2;

    /// <summary>
    /// Spools <paramref name="xps"/> and waits until Windows has converted and spooled it, because that happens inside this
    /// process. Returns the spooler's job id.
    /// </summary>
    /// <param name="outputFile">The file for printers that write one, such as Microsoft Print to PDF; null for real printers.</param>
    /// <exception cref="COMException">The job could not be started or failed while spooling.</exception>
    public static Task<uint> SubmitAsync(string printerName, string jobName, byte[] xps, string? outputFile, CancellationToken cancellationToken) =>
        // The job objects stay on one multithreaded-apartment thread: they cannot move to another thread from a UI thread's apartment.
        Task.Run(() => Submit(printerName, jobName, xps, outputFile, cancellationToken), cancellationToken);

    private static uint Submit(string printerName, string jobName, byte[] xps, string? outputFile, CancellationToken cancellationToken)
    {
        using var completion = new ManualResetEvent(false);
        Marshal.ThrowExceptionForHR(StartXpsPrintJob(
            printerName, jobName, outputFile, IntPtr.Zero, completion.SafeWaitHandle.DangerousGetHandle(), null, 0,
            out var job, out var document, out var ticket));
        try
        {
            try
            {
                // An unwritten ticket stream means the queue's own defaults.
                Marshal.ThrowExceptionForHR(ticket.Close());
                for (var offset = 0; offset < xps.Length;)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var chunk = xps.AsSpan(offset, Math.Min(xps.Length - offset, 1 << 20)).ToArray();
                    Marshal.ThrowExceptionForHR(document.Write(chunk, (uint)chunk.Length, out var written));
                    if (written == 0)
                    {
                        throw new COMException("The spooler stopped accepting data.", unchecked((int)0x80004005));
                    }

                    offset += (int)written;
                }

                Marshal.ThrowExceptionForHR(document.Close());
                WaitHandle.WaitAny(new[] { completion, cancellationToken.WaitHandle });
                cancellationToken.ThrowIfCancellationRequested();
            }
            catch
            {
                job.Cancel();
                throw;
            }

            Marshal.ThrowExceptionForHR(job.GetJobStatus(out var status));
            if (status.Completion != Completed)
            {
                throw new COMException(
                    status.Completion == Cancelled ? "The print job was cancelled." : $"Spooling failed with 0x{status.JobStatus:X8}.",
                    status.JobStatus);
            }

            return status.JobId;
        }
        finally
        {
            Marshal.ReleaseComObject(ticket);
            Marshal.ReleaseComObject(document);
            Marshal.ReleaseComObject(job);
        }
    }

    [DllImport("XpsPrint.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int StartXpsPrintJob(
        string printerName,
        string? jobName,
        string? outputFileName,
        IntPtr progressEvent,
        IntPtr completionEvent,
        byte[]? printablePagesOn,
        uint printablePagesOnCount,
        out IXpsPrintJob xpsPrintJob,
        out IXpsPrintJobStream documentStream,
        out IXpsPrintJobStream printTicketStream);

    [StructLayout(LayoutKind.Sequential)]
    private struct XpsJobStatus
    {
        public uint JobId;
        public int CurrentDocument;
        public int CurrentPage;
        public int CurrentPageTotal;
        public int Completion;
        public int JobStatus;
    }

    [ComImport, Guid("5ab89b06-8194-425f-ab3b-d7a96e350161"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IXpsPrintJob
    {
        [PreserveSig]
        int Cancel();

        [PreserveSig]
        int GetJobStatus(out XpsJobStatus jobStatus);
    }

    [ComImport, Guid("7a77dc5f-45d6-4dff-9307-d8cb846347ca"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IXpsPrintJobStream
    {
        // ISequentialStream
        [PreserveSig]
        int Read([Out, MarshalAs(UnmanagedType.LPArray, SizeParamIndex = 1)] byte[] buffer, uint count, out uint read);

        [PreserveSig]
        int Write([In, MarshalAs(UnmanagedType.LPArray, SizeParamIndex = 1)] byte[] buffer, uint count, out uint written);

        [PreserveSig]
        int Close();
    }
}
