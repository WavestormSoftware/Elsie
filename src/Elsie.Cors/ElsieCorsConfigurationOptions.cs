namespace Elsie.Cors;

/// <summary>
/// Config-bindable shape of <see cref="ElsieCorsOptions"/> (section <c>Elsie:Cors</c>). Policies are
/// rebuilt from here when the section reloads; programmatic <see cref="ElsieCorsOptions.AddPolicy"/>
/// configuration remains authoritative when no <c>Elsie:Cors</c> section is present.
/// </summary>
public sealed class ElsieCorsConfigurationOptions
{
    /// <summary>Gets or sets the default policy.</summary>
    public string DefaultPolicy { get; set; } = ElsieCorsOptions.DefaultPolicyName;

    /// <summary>Gets or sets the policies.</summary>
    public Dictionary<string, ElsieCorsPolicyConfiguration> Policies { get; set; } = new(StringComparer.Ordinal);
}

/// <summary>Config-bindable CORS policy definition.</summary>
public sealed class ElsieCorsPolicyConfiguration
{
    /// <summary>Gets or sets a value indicating whether any origin.</summary>
    public bool AllowAnyOrigin { get; set; }
    /// <summary>Gets or sets a value indicating whether any method.</summary>
    public bool AllowAnyMethod { get; set; }
    /// <summary>Gets or sets a value indicating whether any header.</summary>
    public bool AllowAnyHeader { get; set; }
    /// <summary>Gets or sets the origins.</summary>
    public string[] Origins { get; set; } = [];
    /// <summary>Gets or sets the methods.</summary>
    public string[] Methods { get; set; } = [];
    /// <summary>Gets or sets the headers.</summary>
    public string[] Headers { get; set; } = [];
    /// <summary>Gets or sets the exposed headers.</summary>
    public string[] ExposedHeaders { get; set; } = [];
    /// <summary>Gets or sets a value indicating whether credentials.</summary>
    public bool AllowCredentials { get; set; }
    /// <summary>Gets or sets the preflight max age.</summary>
    public TimeSpan? PreflightMaxAge { get; set; }
}
