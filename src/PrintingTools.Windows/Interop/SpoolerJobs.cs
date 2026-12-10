using System.ComponentModel;
using System.Runtime.InteropServices;
using PrintingTools.Core;

namespace PrintingTools.Windows.Interop;

/// <summary>The <c>JOB_STATUS</c> flags of the spooler. None of them means that the job waits for its turn.</summary>
[Flags]
internal enum JobStatus : uint
{
    Paused = 0x0001,
    Error = 0x0002,
    Deleting = 0x0004,
    Spooling = 0x0008,
    Printing = 0x0010,
    Offline = 0x0020,
    PaperOut = 0x0040,
    Printed = 0x0080,
    Deleted = 0x0100,
    Blocked = 0x0200,
    UserIntervention = 0x0400,
    Restarted = 0x0800,
    Complete = 0x1000,
    Retained = 0x2000,
    RenderingLocally = 0x4000,
}

/// <summary>Lists, reads and deletes the jobs of a Windows print queue.</summary>
internal static class SpoolerJobs
{
    private const int ErrorInvalidParameter = 87; // what the spooler reports for a job that does not exist
    private const int ErrorInsufficientBuffer = 122;
    private const uint Level = 2;

    public static IReadOnlyList<PrintJobInfo> List(string printerName, bool includeCompleted)
    {
        using var printer = Open(printerName);
        return ReadAll(printer).Select(ToJobInfo).Where(job => includeCompleted || !HasEnded(job.State)).ToArray();
    }

    public static PrintJobInfo? Find(string printerName, int jobId)
    {
        using var printer = Open(printerName);
        var size = 0u;
        while (true)
        {
            var buffer = Marshal.AllocHGlobal((nint)size);
            try
            {
                if (Win32NativeMethods.GetJob(printer.DangerousGetHandle(), (uint)jobId, Level, buffer, size, out var needed))
                {
                    return ToJobInfo(Marshal.PtrToStructure<Win32NativeMethods.JOB_INFO_2>(buffer));
                }

                var error = Marshal.GetLastPInvokeError();
                if (error == ErrorInvalidParameter)
                {
                    return null;
                }

                if (error != ErrorInsufficientBuffer || needed <= size)
                {
                    throw Failure(error, $"Reading job {jobId} on '{printerName}' failed");
                }

                size = needed;
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }
        }
    }

    public static void Cancel(string printerName, int jobId)
    {
        using var printer = Open(printerName);
        if (!Win32NativeMethods.SetJob(printer.DangerousGetHandle(), (uint)jobId, 0, IntPtr.Zero, Win32NativeMethods.JOB_CONTROL_DELETE))
        {
            throw Failure(Marshal.GetLastPInvokeError(), $"Cancelling job {jobId} on '{printerName}' failed");
        }
    }

    internal static PrintJobInfo ToJobInfo(Win32NativeMethods.JOB_INFO_2 job)
    {
        var status = (JobStatus)job.Status;
        // The text comes from the driver and replaces the flags when it is there.
        var reasons = !string.IsNullOrWhiteSpace(job.pStatus) ? job.pStatus : status == 0 ? null : status.ToString();
        return new PrintJobInfo(
            job.JobId,
            string.IsNullOrWhiteSpace(job.pDocument) ? $"Job {job.JobId}" : job.pDocument,
            ToState(status),
            job.pUserName,
            (int)Math.Min(job.PagesPrinted, int.MaxValue),
            (int)Math.Min(job.TotalPages, int.MaxValue),
            (int)Math.Min(job.Position, int.MaxValue),
            ToTime(job.Submitted),
            reasons);
    }

    /// <summary>Several flags can be set at once: the end of a job counts first, then what keeps it from printing.</summary>
    internal static PrintJobState ToState(JobStatus status) => status switch
    {
        _ when Has(status, JobStatus.Deleting | JobStatus.Deleted) => PrintJobState.Canceled,
        _ when Has(status, JobStatus.Printed | JobStatus.Complete) => PrintJobState.Completed,
        _ when Has(status, JobStatus.Error | JobStatus.Offline | JobStatus.PaperOut | JobStatus.Blocked | JobStatus.UserIntervention) => PrintJobState.Stopped,
        _ when Has(status, JobStatus.Paused) => PrintJobState.PendingHeld,
        _ when Has(status, JobStatus.Printing | JobStatus.RenderingLocally) => PrintJobState.Processing,
        _ => PrintJobState.Pending,
    };

    private static bool Has(JobStatus status, JobStatus flags) => (status & flags) != 0;

    private static bool HasEnded(PrintJobState state) => state is PrintJobState.Canceled or PrintJobState.Completed;

    private static DateTimeOffset? ToTime(Win32NativeMethods.SYSTEMTIME time)
    {
        try
        {
            return new DateTimeOffset(time.Year, time.Month, time.Day, time.Hour, time.Minute, time.Second, time.Milliseconds, TimeSpan.Zero);
        }
        catch (ArgumentOutOfRangeException)
        {
            return null; // the spooler did not fill it in
        }
    }

    private static Win32NativeMethods.JOB_INFO_2[] ReadAll(PrinterHandle printer)
    {
        var size = 0u;
        while (true)
        {
            var buffer = Marshal.AllocHGlobal((nint)size);
            try
            {
                if (Win32NativeMethods.EnumJobs(printer.DangerousGetHandle(), 0, int.MaxValue, Level, buffer, size, out var needed, out var count))
                {
                    var jobs = new Win32NativeMethods.JOB_INFO_2[count];
                    for (var i = 0; i < jobs.Length; i++)
                    {
                        jobs[i] = Marshal.PtrToStructure<Win32NativeMethods.JOB_INFO_2>(buffer + i * Marshal.SizeOf<Win32NativeMethods.JOB_INFO_2>());
                    }

                    return jobs;
                }

                // More jobs can arrive between two calls, so the size is asked for until it is enough.
                var error = Marshal.GetLastPInvokeError();
                if (error != ErrorInsufficientBuffer || needed <= size)
                {
                    throw Failure(error, "Listing the jobs failed");
                }

                size = needed;
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }
        }
    }

    private static PrinterHandle Open(string printerName) =>
        Win32NativeMethods.OpenPrinter(printerName, out var handle, IntPtr.Zero)
            ? new PrinterHandle(handle)
            : throw Failure(Marshal.GetLastPInvokeError(), $"Opening the printer '{printerName}' failed");

    private static Win32Exception Failure(int error, string message) => new(error, $"{message}: {new Win32Exception(error).Message}");
}
