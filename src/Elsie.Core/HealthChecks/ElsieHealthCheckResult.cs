namespace Elsie.HealthChecks;

/// <summary>Outcome of a single health check invocation.</summary>
public sealed class ElsieHealthCheckResult
{
    private ElsieHealthCheckResult(ElsieHealthStatus status, string? description, IReadOnlyDictionary<string, object?>? data)
    {
        Status = status;
        Description = description;
        Data = data;
    }

    /// <summary>Gets the status.</summary>
    public ElsieHealthStatus Status { get; }
    /// <summary>Gets the description.</summary>
    public string? Description { get; }
    /// <summary>Gets the data.</summary>
    public IReadOnlyDictionary<string, object?>? Data { get; }

    /// <summary>Healthy.</summary>
    public static ElsieHealthCheckResult Healthy(string? description = null, IReadOnlyDictionary<string, object?>? data = null) =>
        new(ElsieHealthStatus.Healthy, description, data);

    /// <summary>Degraded.</summary>
    public static ElsieHealthCheckResult Degraded(string? description = null, IReadOnlyDictionary<string, object?>? data = null) =>
        new(ElsieHealthStatus.Degraded, description, data);

    /// <summary>Unhealthy.</summary>
    public static ElsieHealthCheckResult Unhealthy(string? description = null, IReadOnlyDictionary<string, object?>? data = null) =>
        new(ElsieHealthStatus.Unhealthy, description, data);
}
