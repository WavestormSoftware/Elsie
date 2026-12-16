namespace Elsie.Bench.Load;

public sealed class LoadOptions
{
    public string Host { get; set; } = "127.0.0.1";
    public int Port { get; set; } = 5000;
    public int Connections { get; set; } = 32;
    public double WarmupSeconds { get; set; } = 2;
    public double DurationSeconds { get; set; } = 5;
    public int Runs { get; set; } = 3;
    public string? Case { get; set; }
}

public sealed record RunMetrics(
    long Requests,
    long Errors,
    double ElapsedSeconds,
    double Rps,
    double P50Ms,
    double P75Ms,
    double P90Ms,
    double P99Ms,
    string? FirstError)
{
    /// <summary>Host 1-minute load average captured immediately before the server started.</summary>
    public double? HostLoad1 { get; init; }
    public double? HostLoad5 { get; init; }
    public double? HostLoad15 { get; init; }
}

public sealed record CaseResult(
    string Case,
    IReadOnlyList<RunMetrics> Runs,
    RunMetrics Median,
    bool Verified);

public sealed record ProbeResult(
    string Name,
    int Status,
    string Body,
    string? ContentType,
    string? HeaderValue,
    string? Cookie,
    bool ExpectedBodyMatches);

public sealed record LoadReport(
    IReadOnlyList<CaseResult> Cases);
