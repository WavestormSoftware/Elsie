using System.Globalization;
using Elsie.Middleware;
using Microsoft.Extensions.DependencyInjection;

namespace Elsie;

/// <summary>Options for <c>Strict-Transport-Security</c> (HSTS) emitted on HTTPS responses.</summary>
public sealed class ElsieHstsOptions
{
    /// <summary>How long browsers should remember the HTTPS-only rule. Default one year.</summary>
    public TimeSpan MaxAge { get; set; } = TimeSpan.FromDays(365);

    /// <summary>Include subdomains. Default true.</summary>
    public bool IncludeSubDomains { get; set; } = true;

    /// <summary>Append <c>preload</c> (only after confirming the domain is ready). Default false.</summary>
    public bool Preload { get; set; }

    /// <summary>
    /// Override the complete header value. When null the value is built from <see cref="MaxAge"/>,
    /// <see cref="IncludeSubDomains"/> and <see cref="Preload"/>.
    /// </summary>
    public string? HeaderValue { get; set; }

    /// <summary>Build the configured HSTS header value.</summary>
    public string BuildHeaderValue()
    {
        if (!string.IsNullOrWhiteSpace(HeaderValue))
        {
            return HeaderValue!;
        }

        var seconds = Math.Max(0, (long)MaxAge.TotalSeconds);
        var value = $"max-age={seconds.ToString(CultureInfo.InvariantCulture)}";
        if (IncludeSubDomains)
        {
            value += "; includeSubDomains";
        }

        if (Preload)
        {
            value += "; preload";
        }

        return value;
    }
}

/// <summary>Applies HSTS to HTTPS responses only; plain HTTP responses are unchanged.</summary>
public sealed class ElsieHstsMiddleware : IElsieMiddleware
{
    private readonly ElsieHstsOptions _options;

    /// <summary>Initializes a new instance of the ElsieHstsMiddleware class.</summary>
    public ElsieHstsMiddleware(ElsieHstsOptions options)
    {
        _options = options ?? throw new ArgumentNullException(nameof(options));
    }

    /// <summary>Runs the middleware for the request.</summary>
    public async Task InvokeAsync(ElsieContext context, ElsieMiddlewareDelegate next)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(next);

        await next(context).ConfigureAwait(false);
        if (context.Result is { } result
            && ElsieSecurityHeadersMiddleware.IsHttps(context.Request))
        {
            context.Result = result.WithHeader("Strict-Transport-Security", _options.BuildHeaderValue());
        }
    }
}

/// <summary>Opt-in HSTS helper with a sane one-year preset.</summary>
public static class ElsieHstsServiceCollectionExtensions
{
    /// <summary>
    /// Adds HSTS on HTTPS responses. Preset: one year, subdomains included (preload off).
    /// Safe to combine with <c>AddElsieSecurityHeaders</c>; set
    /// <see cref="ElsieSecurityHeadersOptions.StrictTransportSecurity"/> to null there to avoid
    /// duplicate work, or use this helper alone.
    /// </summary>
    public static IServiceCollection AddElsieHsts(
        this IServiceCollection services,
        Action<ElsieHstsOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(services);

        var options = new ElsieHstsOptions();
        configure?.Invoke(options);
        services.AddSingleton(new ElsieMiddlewareSetup(p => p.Use(new ElsieHstsMiddleware(options))));
        return services;
    }
}
