namespace Elsie.HealthChecks;

/// <summary>Aggregate report for a health endpoint invocation.</summary>
public sealed class ElsieHealthReport
{
    /// <summary>Initializes a new instance of the ElsieHealthReport class.</summary>
    public ElsieHealthReport(
        ElsieHealthStatus status,
        TimeSpan totalDuration,
        IReadOnlyDictionary<string, ElsieHealthReportEntry> entries)
    {
        Status = status;
        TotalDuration = totalDuration;
        Entries = entries;
    }

    /// <summary>Gets the status.</summary>
    public ElsieHealthStatus Status { get; }
    /// <summary>Gets the total duration.</summary>
    public TimeSpan TotalDuration { get; }
    /// <summary>Gets the entries.</summary>
    public IReadOnlyDictionary<string, ElsieHealthReportEntry> Entries { get; }
}

/// <summary>Per-check entry in an <see cref="ElsieHealthReport"/>.</summary>
public sealed class ElsieHealthReportEntry
{
    /// <summary>Initializes a new instance of the ElsieHealthReportEntry class.</summary>
    public ElsieHealthReportEntry(
        ElsieHealthStatus status,
        string? description,
        TimeSpan duration,
        IReadOnlyDictionary<string, object?>? data)
    {
        Status = status;
        Description = description;
        Duration = duration;
        Data = data;
    }

    /// <summary>Gets the status.</summary>
    public ElsieHealthStatus Status { get; }
    /// <summary>Gets the description.</summary>
    public string? Description { get; }
    /// <summary>Gets the duration.</summary>
    public TimeSpan Duration { get; }
    /// <summary>Gets the data.</summary>
    public IReadOnlyDictionary<string, object?>? Data { get; }
}
