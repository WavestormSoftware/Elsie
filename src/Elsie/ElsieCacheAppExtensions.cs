using Elsie.Caching;

namespace Elsie.Web;

/// <summary>App-level registration for the general application cache.</summary>
public static class ElsieCacheAppExtensions
{
    /// <summary>
    /// Register the default in-memory app cache and use it with <c>ctx.Cache()</c> or injected
    /// <see cref="IElsieCache"/> services.
    /// </summary>
    public static ElsieApp Cache(this ElsieApp app, Action<ElsieCacheOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(app);
        return app.Services(s => s.AddElsieCache(configure));
    }
}
