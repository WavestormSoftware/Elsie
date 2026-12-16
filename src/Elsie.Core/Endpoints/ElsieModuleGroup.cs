using Elsie.Endpoints;
using Elsie.Routing;

namespace Elsie;

/// <summary>
/// Path-prefixed group created with <see cref="ElsieModule.Group(string)"/>. Conventions set on
/// the group (metadata, filters, policy requirements) apply to every route registered on it
/// afterwards. Routes keep the module's middleware and are registered on the module.
/// </summary>
public sealed class ElsieModuleGroup
{
    private readonly ElsieModule _module;
    private readonly List<object> _metadata = [];
    private readonly List<IElsieEndpointFilter> _filters = [];

    internal ElsieModuleGroup(ElsieModule module, string prefix)
    {
        _module = module ?? throw new ArgumentNullException(nameof(module));
        Prefix = prefix ?? string.Empty;
    }

    /// <summary>Full path prefix applied to routes on this group.</summary>
    public string Prefix { get; }

    /// <summary>Maps a GET route.</summary>
    public RouteBuilder Get(string template, Delegate handler) => Map("GET", template, handler);

    /// <summary>Maps a POST route.</summary>
    public RouteBuilder Post(string template, Delegate handler) => Map("POST", template, handler);

    /// <summary>Maps a PUT route.</summary>
    public RouteBuilder Put(string template, Delegate handler) => Map("PUT", template, handler);

    /// <summary>Maps a PATCH route.</summary>
    public RouteBuilder Patch(string template, Delegate handler) => Map("PATCH", template, handler);

    /// <summary>Maps a DELETE route.</summary>
    public RouteBuilder Delete(string template, Delegate handler) => Map("DELETE", template, handler);

    /// <summary>Maps a HEAD route.</summary>
    public RouteBuilder Head(string template, Delegate handler) => Map("HEAD", template, handler);

    /// <summary>Maps a OPTIONS route.</summary>
    public RouteBuilder Options(string template, Delegate handler) => Map("OPTIONS", template, handler);

    /// <summary>Register a bound delegate handler for an arbitrary HTTP method.</summary>
    public RouteBuilder Map(string method, string template, Delegate handler) =>
        new(_module.AddRoute(method, template, handler, Prefix, _metadata, _filters));

    /// <summary>Register the same bound delegate handler for multiple HTTP methods.</summary>
    public RouteBuilder[] MapMethods(IEnumerable<string> methods, string template, Delegate handler)
    {
        ArgumentNullException.ThrowIfNull(methods);
        ArgumentNullException.ThrowIfNull(handler);
        return methods.Select(m => Map(m, template, handler)).ToArray();
    }

    /// <summary>Add arbitrary metadata to every route registered on the group afterwards.</summary>
    public ElsieModuleGroup WithMetadata(object metadata)
    {
        ArgumentNullException.ThrowIfNull(metadata);
        _metadata.Add(metadata);
        return this;
    }

    /// <summary>Opt into the output cache for every route registered on the group afterwards.</summary>
    public ElsieModuleGroup WithOutputCache(Action<Elsie.Middleware.ElsieOutputCachePolicy>? configure = null)
    {
        var policy = new Elsie.Middleware.ElsieOutputCachePolicy();
        configure?.Invoke(policy);
        _metadata.Add(policy);
        return this;
    }

    /// <summary>Attach output-cache invalidation tags to group routes.</summary>
    public ElsieModuleGroup WithOutputCacheTag(params string[] tags)
    {
        ArgumentNullException.ThrowIfNull(tags);
        foreach (var tag in tags)
        {
            if (!string.IsNullOrWhiteSpace(tag))
            {
                _metadata.Add(new Elsie.Middleware.ElsieOutputCacheTagMetadata(tag));
            }
        }

        return this;
    }

    /// <summary>Tag every route registered on the group afterwards (OpenAPI grouping).</summary>
    public ElsieModuleGroup WithTags(params string[] tags)
    {
        ArgumentNullException.ThrowIfNull(tags);
        foreach (var tag in tags)
        {
            if (!string.IsNullOrWhiteSpace(tag))
            {
                _metadata.Add(new ElsieTagMetadata(tag));
            }
        }

        return this;
    }

    /// <summary>Require an authenticated principal (and optional named policies) for group routes.</summary>
    public ElsieModuleGroup RequireAuthorization(params string[] policies)
    {
        var requirements = new ElsieAuthorizationRequirements();
        requirements.Add(policies ?? []);
        _metadata.Add(requirements);
        return this;
    }

    /// <summary>Allow anonymous access for group routes even when the module requires auth.</summary>
    public ElsieModuleGroup AllowAnonymous()
    {
        _metadata.Add(ElsieAllowAnonymousMetadata.Instance);
        return this;
    }

    /// <summary>Require a CORS policy for group routes.</summary>
    public ElsieModuleGroup RequireCors(string? policy = null)
    {
        _metadata.Add(new ElsieCorsMetadata(policy));
        return this;
    }

    /// <summary>Shorthand for <see cref="RequireCors(string?)"/>.</summary>
    public ElsieModuleGroup Cors(string? policy = null) => RequireCors(policy);

    /// <summary>Require a rate-limiting policy for group routes.</summary>
    public ElsieModuleGroup RequireRateLimiting(string? policy = null)
    {
        _metadata.Add(new ElsieRateLimitingMetadata(policy));
        return this;
    }

    /// <summary>Shorthand for <see cref="RequireRateLimiting(string?)"/>.</summary>
    public ElsieModuleGroup RateLimit(string? policy = null) => RequireRateLimiting(policy);

    /// <summary>Add an endpoint filter to every route registered on the group afterwards.</summary>
    public ElsieModuleGroup AddEndpointFilter(IElsieEndpointFilter filter)
    {
        ArgumentNullException.ThrowIfNull(filter);
        _filters.Add(filter);
        return this;
    }

    /// <summary>Add an inline endpoint filter to every route registered on the group afterwards.</summary>
    public ElsieModuleGroup WithFilter(
        Func<ElsieEndpointFilterContext, ElsieEndpointFilterDelegate, ValueTask<object?>> filter)
    {
        ArgumentNullException.ThrowIfNull(filter);
        _filters.Add(new InlineEndpointFilter(filter));
        return this;
    }

    private sealed class InlineEndpointFilter(
        Func<ElsieEndpointFilterContext, ElsieEndpointFilterDelegate, ValueTask<object?>> filter)
        : IElsieEndpointFilter
    {
        public ValueTask<object?> InvokeAsync(ElsieEndpointFilterContext context, ElsieEndpointFilterDelegate next) =>
            filter(context, next);
    }
}
