namespace Elsie.HealthChecks;

/// <summary>Aggregate or per-check health status.</summary>
public enum ElsieHealthStatus
{
    /// <summary>The healthy value.</summary>
    Healthy = 0,
    /// <summary>The degraded value.</summary>
    Degraded = 1,
    /// <summary>The unhealthy value.</summary>
    Unhealthy = 2
}
