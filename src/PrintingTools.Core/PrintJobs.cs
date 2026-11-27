namespace PrintingTools.Core;

/// <summary>The backend's state for one print job, independent of IPP or the Win32 spooler.</summary>
public enum PrintJobState
{
    Unknown = 0,
    Pending,
    PendingHeld,
    Processing,
    Stopped,
    Canceled,
    Aborted,
    Completed,
}

/// <summary>One job as the backend reports it. Page counts are zero when the backend does not report them.</summary>
public sealed class PrintJobInfo
{
    public PrintJobInfo(
        int id,
        string name,
        PrintJobState state,
        string? user = null,
        int pagesPrinted = 0,
        int totalPages = 0,
        int position = 0,
        DateTimeOffset? submittedAt = null,
        string? stateReasons = null)
    {
        if (id < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(id), id, "A job id cannot be negative.");
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        Id = id;
        Name = name;
        State = state;
        User = user;
        PagesPrinted = pagesPrinted;
        TotalPages = totalPages;
        Position = position;
        SubmittedAt = submittedAt;
        StateReasons = stateReasons;
    }

    public int Id { get; }

    public string Name { get; }

    public PrintJobState State { get; }

    public string? User { get; }

    public int PagesPrinted { get; }

    public int TotalPages { get; }

    public int Position { get; }

    public DateTimeOffset? SubmittedAt { get; }

    public string? StateReasons { get; }
}

/// <summary>
/// Job inspection and control, separate from <see cref="IPrintAdapter"/> so an adapter that can only print does not have to fake it.
/// </summary>
public interface IPrintJobAdapter
{
    /// <summary>Lists the queue's jobs; completed/cancelled jobs are included only when <paramref name="includeCompleted"/> is true.</summary>
    Task<IReadOnlyList<PrintJobInfo>> GetJobsAsync(
        PrinterId printerId,
        bool includeCompleted = false,
        CancellationToken cancellationToken = default);

    /// <summary>Reads one job, or null when the backend no longer knows it.</summary>
    Task<PrintJobInfo?> GetJobAsync(PrinterId printerId, int jobId, CancellationToken cancellationToken = default);

    /// <summary>Cancels a queued or printing job.</summary>
    Task CancelJobAsync(PrinterId printerId, int jobId, CancellationToken cancellationToken = default);
}
