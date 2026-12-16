using Elsie.Caching;
using Elsie.Middleware;
using Microsoft.Extensions.DependencyInjection;
using StackExchange.Redis;

namespace Elsie.Extensions.Redis;

/// <summary>DI registration helpers for Redis-backed Elsie cache stores.</summary>
public static class RedisElsieServiceCollectionExtensions
{
    /// <summary>Register <see cref="RedisElsieCache"/> as the app <see cref="IElsieCache"/>.</summary>
    public static IServiceCollection AddElsieRedisCache(
        this IServiceCollection services,
        IConnectionMultiplexer connection,
        Action<RedisElsieOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(connection);
        var options = BuildOptions(configure);
        services.AddSingleton(options);
        services.AddSingleton<IElsieCache>(_ => new RedisElsieCache(connection, options));
        return services;
    }

    /// <summary>Register <see cref="RedisOutputCacheStore"/> as the <see cref="IOutputCacheStore"/>.</summary>
    public static IServiceCollection AddElsieRedisOutputCache(
        this IServiceCollection services,
        IConnectionMultiplexer connection,
        Action<RedisElsieOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(connection);
        var options = BuildOptions(configure);
        services.AddSingleton(options);
        services.AddSingleton<IOutputCacheStore>(_ => new RedisOutputCacheStore(connection, options));
        return services;
    }

    /// <summary>
    /// Register the Redis app cache, distributed output-cache store and Core app-session data
    /// store (<c>ctx.Session()</c>) over one shared connection multiplexer. Call
    /// <c>AddOutputCaching()</c> / <c>UseOutputCaching()</c> and <c>AddElsieSession()</c> to
    /// enable middleware; <c>AddElsieSession()</c> keeps this session store.
    /// </summary>
    public static IServiceCollection AddElsieRedis(
        this IServiceCollection services,
        IConnectionMultiplexer connection,
        Action<RedisElsieOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(connection);
        var options = BuildOptions(configure);
        services.AddSingleton(options);
        services.AddSingleton<IElsieCache>(_ => new RedisElsieCache(connection, options));
        services.AddSingleton<IOutputCacheStore>(_ => new RedisOutputCacheStore(connection, options));
        services.AddSingleton<IElsieSessionDataStore>(_ => new RedisElsieSessionDataStore(connection, options));
        return services;
    }

    /// <summary>Register only the Redis-backed Core app-session data store.</summary>
    public static IServiceCollection AddElsieRedisSessionDataStore(
        this IServiceCollection services,
        IConnectionMultiplexer connection,
        Action<RedisElsieOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(connection);
        var options = BuildOptions(configure);
        services.AddSingleton(options);
        services.AddSingleton<IElsieSessionDataStore>(_ => new RedisElsieSessionDataStore(connection, options));
        return services;
    }

    private static RedisElsieOptions BuildOptions(Action<RedisElsieOptions>? configure)
    {
        var options = new RedisElsieOptions();
        configure?.Invoke(options);
        return options;
    }
}
