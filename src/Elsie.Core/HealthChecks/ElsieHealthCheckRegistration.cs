namespace Elsie.HealthChecks;

/// <summary>Named health check with optional tags (e.g. <see cref="ElsieHealthCheckTags.Ready"/>).</summary>
public sealed class ElsieHealthCheckRegistration
{
    internal ElsieHealthCheckRegistration(
        string name,
        Func<IServiceProvider, CancellationToken, Task<ElsieHealthCheckResult>> check,
        IReadOnlyList<string> tags)
    {
        Name = name;
        Check = check;
        Tags = tags;
    }

    /// <summary>Gets the name.</summary>
    public string Name { get; }
    /// <summary>Gets the check.</summary>
    public Func<IServiceProvider, CancellationToken, Task<ElsieHealthCheckResult>> Check { get; }
    /// <summary>Gets the tags.</summary>
    public IReadOnlyList<string> Tags { get; }

    /// <summary>Returns whether tag.</summary>
    public bool HasTag(string tag) =>
        Tags.Any(t => string.Equals(t, tag, StringComparison.OrdinalIgnoreCase));
}
