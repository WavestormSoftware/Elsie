using System.Globalization;
using Elsie.Endpoints;
using Elsie.Middleware;
using Microsoft.Extensions.DependencyInjection;

namespace Elsie.RateLimiting;

/// <summary>
/// Applies the rate-limit policy named by an endpoint's <c>RequireRateLimiting(...)</c> /
/// <c>RateLimit(...)</c> metadata. Endpoints without metadata use the default policy when one is
/// configured. Responses carry <c>RateLimit-Limit</c>, <c>RateLimit-Remaining</c> and
/// <c>RateLimit-Reset</c> (delta seconds); a limited request returns 429 problem+json with
/// <c>Retry-After</c>.
/// </summary>
public sealed class ElsieRateLimitingMiddleware : IElsieMiddleware
{
    private readonly ElsieRateLimitingOptions _options;

    /// <summary>Initializes a new instance of the ElsieRateLimitingMiddleware class.</summary>
    public ElsieRateLimitingMiddleware(ElsieRateLimitingOptions options)
    {
        _options = options ?? throw new ArgumentNullException(nameof(options));
    }

    /// <inheritdoc />
    public async Task InvokeAsync(ElsieContext context, ElsieMiddlewareDelegate next)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(next);

        var metadata = context.Endpoint?.GetMetadata<ElsieRateLimitingMetadata>();
        ElsieRateLimitingPolicy? policy;
        string policyName;

        if (metadata is not null)
        {
            policyName = metadata.PolicyName ?? _options.DefaultPolicy;
            if (!_options.TryGetPolicy(policyName, out policy))
            {
                throw new InvalidOperationException(
                    $"Rate-limiting policy '{policyName}' is not registered. Add it with AddElsieRateLimiting(o => o.AddPolicy(...)).");
            }
        }
        else
        {
            policyName = _options.DefaultPolicy;
            if (!_options.TryGetPolicy(policyName, out policy))
            {
                await next(context).ConfigureAwait(false);
                return;
            }
        }

        var store = policy.Store!;
        var partition = policy.PartitionKey(context) ?? "unknown";
        var key = string.Concat(policyName, ":", partition);

        if (!store.TryAcquire(key, out var retryAfter))
        {
            context.Result = AttachHeaders(store, key, ElsieRateLimit.TooManyRequests(retryAfter));
            return;
        }

        await next(context).ConfigureAwait(false);

        if (context.Result is not null)
        {
            context.Result = AttachHeaders(store, key, context.Result);
        }
    }

    private static ElsieResult AttachHeaders(IRateLimitStore store, string key, ElsieResult result)
    {
        RateLimitCounters counters;
        try
        {
            if (!store.TryPeek(key, out counters))
            {
                return result;
            }
        }
        catch (NotSupportedException)
        {
            return result;
        }

        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var reset = Math.Max(0, counters.ResetUnixSeconds - now);
        return result
            .WithHeader("RateLimit-Limit", counters.Limit.ToString(CultureInfo.InvariantCulture))
            .WithHeader("RateLimit-Remaining", counters.Remaining.ToString(CultureInfo.InvariantCulture))
            .WithHeader("RateLimit-Reset", reset.ToString(CultureInfo.InvariantCulture));
    }
}

/// <summary>DI registration for named rate-limit policies and <see cref="ElsieRateLimitingMiddleware"/>.</summary>
public static class ElsieRateLimitingServiceCollectionExtensions
{
    /// <summary>
    /// Register named rate-limiting policies and add <see cref="ElsieRateLimitingMiddleware"/> to the
    /// application pipeline. Enforced on endpoints carrying <c>RequireRateLimiting(...)</c> /
    /// <c>RateLimit(...)</c> metadata, and on all endpoints when a default policy is configured.
    /// </summary>
    public static IServiceCollection AddElsieRateLimiting(
        this IServiceCollection services,
        Action<ElsieRateLimitingOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.AddElsie();

        var options = services
            .FirstOrDefault(static d => d.ServiceType == typeof(ElsieRateLimitingOptions))?
            .ImplementationInstance as ElsieRateLimitingOptions;
        if (options is null)
        {
            options = new ElsieRateLimitingOptions();
            services.AddSingleton(options);
        }

        configure?.Invoke(options);

        if (!services.Any(static d => d.ServiceType == typeof(ElsieRateLimitingMiddleware)))
        {
            services.AddSingleton<ElsieRateLimitingMiddleware>();
            services.AddSingleton(new ElsieMiddlewareSetup(p => p.Use<ElsieRateLimitingMiddleware>()));
        }

        return services;
    }
}
