using System.Security.Cryptography;
using System.Text;
using Elsie.Endpoints;
using Elsie.Middleware;
using Elsie.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Elsie;

/// <summary>A named API key with optional scopes.</summary>
public sealed class ElsieApiKey
{
    /// <summary>Initializes a new instance of the ElsieApiKey class.</summary>
    public ElsieApiKey(string key, string? name = null, params string[] scopes)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        Key = key;
        Name = name ?? "key";
        Scopes = scopes ?? [];
    }

    /// <summary>Gets the key.</summary>
    public string Key { get; }
    /// <summary>Gets the name.</summary>
    public string Name { get; }
    /// <summary>Gets the scopes.</summary>
    public IReadOnlyList<string> Scopes { get; }
}

/// <summary>Configuration for <see cref="ElsieApiKeyAuthMiddleware"/>.</summary>
public sealed class ElsieApiKeyOptions
{
    /// <summary>Request header carrying the key (default <c>X-Api-Key</c>).</summary>
    public string HeaderName { get; set; } = "X-Api-Key";

    /// <summary>Optional query parameter carrying the key (default null; headers are safer).</summary>
    public string? QueryParameter { get; set; }

    /// <summary><c>WWW-Authenticate</c> realm (default <c>Elsie</c>).</summary>
    public string Realm { get; set; } = "Elsie";

    /// <summary>Require a key for every endpoint, not only those with <c>RequireApiKey()</c>.</summary>
    public bool RequireForAll { get; set; }

    /// <summary>Registered keys.</summary>
    public List<ElsieApiKey> Keys { get; } = [];

    /// <summary>Register a key (optionally named, with scopes).</summary>
    public ElsieApiKeyOptions AddKey(string key, string? name = null, params string[] scopes)
    {
        Keys.Add(new ElsieApiKey(key, name, scopes));
        return this;
    }
}

/// <summary>Marks an endpoint as requiring an API key (<c>RequireApiKey()</c>).</summary>
public sealed class ElsieApiKeyMetadata
{
    private ElsieApiKeyMetadata()
    {
    }

    /// <summary>Gets the shared instance.</summary>
    public static ElsieApiKeyMetadata Instance { get; } = new();
}

/// <summary>Constant-time API-key authentication with problem+json 401 responses.</summary>
public sealed class ElsieApiKeyAuthMiddleware : IElsieMiddleware
{
    internal const string ItemKey = "__elsie_api_key";
    internal const string ScopesKey = "__elsie_api_key_scopes";

    private readonly ElsieApiKeyOptions _options;

    /// <summary>Initializes a new instance of the ElsieApiKeyAuthMiddleware class.</summary>
    public ElsieApiKeyAuthMiddleware(ElsieApiKeyOptions options)
    {
        _options = options ?? throw new ArgumentNullException(nameof(options));
        if (_options.Keys.Count == 0)
        {
            throw new InvalidOperationException("AddElsieApiKeyAuth requires at least one key (o.AddKey(...)).");
        }
    }

    /// <summary>Runs the middleware for the request.</summary>
    public async Task InvokeAsync(ElsieContext context, ElsieMiddlewareDelegate next)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(next);

        var required = _options.RequireForAll ||
                       context.Endpoint?.GetMetadata<ElsieApiKeyMetadata>() is not null;
        if (!required || context.Endpoint?.GetMetadata<ElsieAllowAnonymousMetadata>() is not null)
        {
            await next(context).ConfigureAwait(false);
            return;
        }

        var provided = context.Request.GetHeader(_options.HeaderName);
        if (string.IsNullOrEmpty(provided) && !string.IsNullOrWhiteSpace(_options.QueryParameter))
        {
            provided = context.Request.GetQuery(_options.QueryParameter!);
        }

        if (string.IsNullOrEmpty(provided))
        {
            context.Result = Unauthorized("API key required.");
            return;
        }

        ElsieApiKey? match = null;
        // Compare against every key without early exit so timing does not reveal a prefix match.
        foreach (var candidate in _options.Keys)
        {
            if (FixedTimeEquals(provided, candidate.Key))
            {
                match = candidate;
            }
        }

        if (match is null)
        {
            context.Result = Unauthorized("Invalid API key.");
            return;
        }

        context.Request.Items[ItemKey] = match.Name;
        context.Request.Items[ScopesKey] = match.Scopes;
        await next(context).ConfigureAwait(false);
    }

    private ElsieResult Unauthorized(string detail) =>
        ElsieResult.Problem(401, "Unauthorized", detail)
            .WithHeader("WWW-Authenticate", $"ApiKey realm=\"{_options.Realm}\"");

    private static bool FixedTimeEquals(string a, string b) =>
        CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(a), Encoding.UTF8.GetBytes(b));
}

/// <summary>API-key auth DI registration, conventions and context access.</summary>
public static class ElsieApiKeyAuthExtensions
{
    /// <summary>Register constant-time API-key authentication (keys come from <see cref="ElsieApiKeyOptions.AddKey"/>).</summary>
    public static IServiceCollection AddElsieApiKeyAuth(
        this IServiceCollection services,
        Action<ElsieApiKeyOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configure);
        services.AddElsie();
        var options = new ElsieApiKeyOptions();
        configure(options);
        services.AddSingleton(options);
        services.TryAddSingleton<ElsieApiKeyAuthMiddleware>();
        services.AddSingleton(new ElsieMiddlewareSetup(p => p.Use<ElsieApiKeyAuthMiddleware>()));
        return services;
    }

    /// <summary>Require an API key for this endpoint.</summary>
    public static RouteBuilder RequireApiKey(this RouteBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.Descriptor.AddMetadata(ElsieApiKeyMetadata.Instance);
        return builder;
    }

    /// <summary>Require an API key for every endpoint mapped on this builder.</summary>
    public static TBuilder RequireApiKey<TBuilder>(this TBuilder builder)
        where TBuilder : IElsieEndpointRouteBuilder
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.Conventions.AddMetadata(ElsieApiKeyMetadata.Instance);
        return builder;
    }

    /// <summary>Require an API key for every route registered on this module group.</summary>
    public static ElsieModuleGroup RequireApiKey(this ElsieModuleGroup group)
    {
        ArgumentNullException.ThrowIfNull(group);
        group.WithMetadata(ElsieApiKeyMetadata.Instance);
        return group;
    }

    /// <summary>The authenticated key name, or null when the request is anonymous.</summary>
    public static string? ApiKeyName(this ElsieContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        return context.Request.Items.TryGetValue(ElsieApiKeyAuthMiddleware.ItemKey, out var value)
            ? value as string
            : null;
    }

    /// <summary>Scopes attached to the authenticated key (empty when anonymous).</summary>
    public static IReadOnlyList<string> ApiKeyScopes(this ElsieContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        return context.Request.Items.TryGetValue(ElsieApiKeyAuthMiddleware.ScopesKey, out var value) &&
               value is IReadOnlyList<string> scopes
            ? scopes
            : [];
    }
}
