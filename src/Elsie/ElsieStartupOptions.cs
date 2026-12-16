namespace Elsie.Web;

/// <summary>Options for the clean startup block printed when the server binds.</summary>
public sealed class ElsieStartupOptions
{
    /// <summary>When true (default), print the startup block. Set false to suppress it.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>When true, print the full aligned route table instead of only per-method counts.</summary>
    public bool VerboseRoutes { get; set; } = false;

    /// <summary>Alias for <see cref="VerboseRoutes"/> (also accepted from configuration).</summary>
    public bool Verbose
    {
        get => VerboseRoutes;
        set => VerboseRoutes = value;
    }
}
