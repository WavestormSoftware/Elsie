namespace Elsie.Cors;

/// <summary>Named CORS policies. Default policy name is <see cref="DefaultPolicyName"/>.</summary>
public sealed class ElsieCorsOptions
{
    /// <summary>Gets or sets the default policy name.</summary>
    public const string DefaultPolicyName = "Default";

    private readonly Dictionary<string, ElsieCorsPolicy> _policies =
        new(StringComparer.Ordinal);

    /// <summary>Gets or sets the default policy.</summary>
    public string DefaultPolicy { get; set; } = DefaultPolicyName;

    /// <summary>Adds default policy.</summary>
    public ElsieCorsOptions AddDefaultPolicy(Action<ElsieCorsPolicy> configure) =>
        AddPolicy(DefaultPolicyName, configure);

    /// <summary>Adds policy.</summary>
    public ElsieCorsOptions AddPolicy(string name, Action<ElsieCorsPolicy> configure)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(configure);

        var policy = new ElsieCorsPolicy();
        configure(policy);
        if (policy.AllowAnyOrigin && policy.SupportsCredentials)
        {
            throw new InvalidOperationException(
                "CORS policy cannot allow any origin ('*') when credentials are enabled.");
        }

        _policies[name] = policy;
        return this;
    }

    /// <summary>Tries to get policy.</summary>
    public bool TryGetPolicy(string name, out ElsieCorsPolicy policy) =>
        _policies.TryGetValue(name, out policy!);

    /// <summary>Gets required policy.</summary>
    public ElsieCorsPolicy GetRequiredPolicy(string name)
    {
        if (TryGetPolicy(name, out var policy))
        {
            return policy;
        }

        throw new InvalidOperationException($"CORS policy '{name}' is not registered.");
    }

    /// <summary>Copies the default policy and all named policies from <paramref name="source"/> (reload plumbing).</summary>
    internal void CopyFrom(ElsieCorsOptions source)
    {
        ArgumentNullException.ThrowIfNull(source);
        DefaultPolicy = source.DefaultPolicy;
        _policies.Clear();
        foreach (var (name, policy) in source._policies)
        {
            _policies[name] = policy.Clone();
        }
    }
}
