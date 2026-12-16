using Elsie.Middleware;
using Elsie.Routing;
using Elsie.Web;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace Elsie.Cors;

/// <summary>Represents cors service collection extensions.</summary>
public static class ElsieCorsServiceCollectionExtensions
{
    /// <summary>
    /// Registers CORS options and <see cref="ElsieCorsMiddleware"/> into the app middleware
    /// pipeline (preflight short-circuit + ACAO headers on the way out).
    /// The <c>Elsie:Cors</c> config section binds via <see cref="IOptionsMonitor{T}"/> when present
    /// and reloads are applied to the live options (hot reload of origins/methods/headers).
    /// The legacy <c>IElsieRequestFilter</c> preflight + ACAO after-hook wiring is removed.
    /// </summary>
    public static IServiceCollection AddElsieCors(
        this IServiceCollection services,
        Action<ElsieCorsOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        return services.AddElsieCors(configuration: null, configure);
    }

    /// <inheritdoc cref="AddElsieCors(IServiceCollection, Action{ElsieCorsOptions}?)"/>
    public static IServiceCollection AddElsieCors(
        this IServiceCollection services,
        IConfiguration? configuration,
        Action<ElsieCorsOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddElsie();
        var options = new ElsieCorsOptions();
        configure?.Invoke(options);
        if (!options.TryGetPolicy(options.DefaultPolicy, out _))
        {
            options.AddDefaultPolicy(_ => { });
        }

        services.AddSingleton(options);
        services.AddOptions<ElsieCorsOptions>().Configure(o => o.CopyFrom(options));
        services.AddOptions<ElsieCorsConfigurationOptions>();
        if (configuration is not null)
        {
            services.AddOptions<ElsieCorsConfigurationOptions>().BindConfiguration("Elsie:Cors");
        }

        services.TryAddSingleton<ElsieCorsConfigRelay>();
        services.TryAddSingleton<ElsieCorsApplier>();
        services.TryAddSingleton<ElsieCorsMiddleware>(sp => new ElsieCorsMiddleware(
            sp.GetRequiredService<ElsieCorsOptions>(),
            sp.GetRequiredService<ElsieCorsConfigRelay>(),
            sp.GetRequiredService<RouteTable>(),
            sp.GetRequiredService<ElsieCorsApplier>()));
        // Outer: CORS headers must also reach error results from the exception handler.
        services.AddSingleton(new ElsieMiddlewareSetup(p => p.UseElsieCors()) { Outer = true });

        return services;
    }
}

/// <summary>Applies CORS headers to Elsie results after the handler runs.</summary>
internal sealed class ElsieCorsApplier
{
    private readonly ElsieCorsOptions _options;

    public ElsieCorsApplier(ElsieCorsOptions options, ElsieCorsConfigRelay relay, RouteTable routes)
    {
        _options = options;
        _ = relay; // constructed so config reload forwarding is live
        _ = routes;
    }

    public ElsieResult Apply(ElsieContext ctx, ElsieResult result)
    {
        var origin = ctx.Request.GetHeader("Origin");
        if (string.IsNullOrEmpty(origin))
        {
            return result;
        }

        var policy = ElsieCorsPolicyResolver.Resolve(_options, ctx.Endpoint);

        // Responses whose headers depend on Origin must be cached per origin (even for denied
        // origins, which get no ACAO while an allowed origin would).
        if (!policy.AllowAnyOrigin || policy.SupportsCredentials)
        {
            result = ElsieCorsHeaders.WithVary(result, "Origin");
        }

        if (!ElsieCorsEvaluator.TryBuildActualHeaders(policy, origin, out var headers))
        {
            return result;
        }

        return ElsieCorsHeaders.Apply(result, headers);
    }
}


/// <summary>Represents cors app extensions.</summary>
public static class ElsieCorsAppExtensions
{
    /// <summary>Register CORS on an <see cref="ElsieApp"/>.</summary>
    public static ElsieApp Cors(this ElsieApp app, Action<ElsieCorsOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(app);
        return app.Services(s => s.AddElsieCors(configure));
    }
}
