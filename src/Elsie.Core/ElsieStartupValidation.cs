namespace Elsie;

/// <summary>Environment information passed to startup validators.</summary>
public sealed class ElsieStartupContext
{
    public ElsieStartupContext(string environmentName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(environmentName);
        EnvironmentName = environmentName;
    }

    public string EnvironmentName { get; }

    public bool IsDevelopment =>
        string.Equals(EnvironmentName, "Development", StringComparison.OrdinalIgnoreCase);

    public bool IsProduction =>
        string.Equals(EnvironmentName, "Production", StringComparison.OrdinalIgnoreCase);
}

/// <summary>
/// Validate security-critical configuration when the app starts (before sockets bind).
/// Validators throw <see cref="InvalidOperationException"/> with an actionable message.
/// </summary>
public interface IElsieStartupValidator
{
    void Validate(ElsieStartupContext context);
}
