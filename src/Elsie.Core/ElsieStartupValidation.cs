namespace Elsie;

/// <summary>Environment information passed to startup validators.</summary>
public sealed class ElsieStartupContext
{
    /// <summary>Initializes a new instance of the ElsieStartupContext class.</summary>
    public ElsieStartupContext(string environmentName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(environmentName);
        EnvironmentName = environmentName;
    }

    /// <summary>Gets the environment name.</summary>
    public string EnvironmentName { get; }

    /// <summary>Gets a value indicating whether development.</summary>
    public bool IsDevelopment =>
        string.Equals(EnvironmentName, "Development", StringComparison.OrdinalIgnoreCase);

    /// <summary>Gets a value indicating whether production.</summary>
    public bool IsProduction =>
        string.Equals(EnvironmentName, "Production", StringComparison.OrdinalIgnoreCase);
}

/// <summary>
/// Validate security-critical configuration when the app starts (before sockets bind).
/// Validators throw <see cref="InvalidOperationException"/> with an actionable message.
/// </summary>
public interface IElsieStartupValidator
{
    /// <summary>Validates .</summary>
    void Validate(ElsieStartupContext context);
}
