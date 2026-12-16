using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Elsie.Caching;

/// <summary>DI registration and request helper for <see cref="IElsieCache"/>.</summary>
public static class ElsieCacheServiceCollectionExtensions
{
    /// <summary>
    /// Register the default in-memory <see cref="IElsieCache"/> (bounded LRU + cleanup sweep).
    /// Register a custom or Redis <see cref="IElsieCache"/> to replace the default.
    /// </summary>
    public static IServiceCollection AddElsieCache(
        this IServiceCollection services,
        Action<ElsieCacheOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.AddElsie();

        var options = new ElsieCacheOptions();
        configure?.Invoke(options);
        services.AddSingleton(options);
        services.TryAddSingleton<IElsieCache, InMemoryElsieCache>();
        return services;
    }

    /// <summary>Resolve the app cache for the current request.</summary>
    public static IElsieCache Cache(this ElsieContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        return context.GetRequiredService<IElsieCache>();
    }
}
