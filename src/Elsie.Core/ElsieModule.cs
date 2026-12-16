using Elsie.Middleware;
using Elsie.Routing;

namespace Elsie;

/// <summary>
/// Base type for feature modules that register HTTP routes.
/// </summary>
public abstract class ElsieModule
{
    private readonly List<RouteDescriptor> _routes = [];
    private string _pathPrefix = string.Empty;

    /// <summary>
    /// Module-scoped middleware. Runs for routes registered on this module only, between the
    /// application pipeline and the route handler (FIFO pre / LIFO post).
    /// </summary>
    public ElsieMiddlewarePipeline Middleware { get; } = new();

    /// <summary>Add an inline middleware component scoped to this module's routes.</summary>
    protected void Use(Func<ElsieContext, ElsieMiddlewareDelegate, Task> middleware)
    {
        ArgumentNullException.ThrowIfNull(middleware);
        Middleware.Use(middleware);
    }

    /// <summary>Add a middleware instance directly (shared across requests), scoped to this module's routes.</summary>
    protected void Use(IElsieMiddleware middleware)
    {
        ArgumentNullException.ThrowIfNull(middleware);
        Middleware.Use(middleware);
    }

    /// <summary>Add a DI-resolved middleware component scoped to this module's routes.</summary>
    protected void Use<TMiddleware>()
        where TMiddleware : class, IElsieMiddleware
    {
        Middleware.Use<TMiddleware>();
    }

    /// <summary>Add a before-hook style gate scoped to this module's routes.</summary>
    protected void Use(Func<ElsieContext, ElsieResult?> gate)
    {
        ArgumentNullException.ThrowIfNull(gate);
        Middleware.Use(gate);
    }

    /// <summary>Add an after-hook style transform scoped to this module's routes.</summary>
    protected void Use(Func<ElsieContext, ElsieResult, ElsieResult> after)
    {
        ArgumentNullException.ThrowIfNull(after);
        Middleware.Use(after);
    }

    /// <summary>Current path prefix applied to newly registered routes.</summary>
    protected string PathPrefix => _pathPrefix;

    /// <summary>Gets the routes.</summary>
    public IReadOnlyList<RouteDescriptor> Routes => _routes;

    /// <summary>
    /// Sets a base path prepended to every route registered after this call.
    /// Pass <c>"/"</c> or empty to clear. Prefer <see cref="Group(string, Action)"/> for nested scopes.
    /// </summary>
    protected void Path(string prefix) => _pathPrefix = NormalizePrefix(prefix);

    /// <summary>
    /// Temporarily extends the path prefix, runs <paramref name="configure"/>, then restores it.
    /// </summary>
    protected void Group(string prefix, Action configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        var previous = _pathPrefix;
        _pathPrefix = CombinePaths(_pathPrefix, prefix);
        try
        {
            configure();
        }
        finally
        {
            _pathPrefix = previous;
        }
    }

    /// <summary>Maps a GET route.</summary>
    protected RouteBuilder Get(string template, Func<ElsieResult> handler) =>
        Map("GET", template, handler);

    /// <summary>Maps a GET route.</summary>
    protected RouteBuilder Get(string template, Func<ElsieContext, ElsieResult> handler) =>
        Map("GET", template, handler);

    /// <summary>Maps a GET route.</summary>
    protected RouteBuilder Get(string template, Func<ElsieContext, CancellationToken, Task<ElsieResult>> handler) =>
        Map("GET", template, handler);

    /// <summary>Maps a POST route.</summary>
    protected RouteBuilder Post(string template, Func<ElsieResult> handler) =>
        Map("POST", template, handler);

    /// <summary>Maps a POST route.</summary>
    protected RouteBuilder Post(string template, Func<ElsieContext, ElsieResult> handler) =>
        Map("POST", template, handler);

    /// <summary>Maps a POST route.</summary>
    protected RouteBuilder Post(string template, Func<ElsieContext, CancellationToken, Task<ElsieResult>> handler) =>
        Map("POST", template, handler);

    /// <summary>Maps a PUT route.</summary>
    protected RouteBuilder Put(string template, Func<ElsieResult> handler) =>
        Map("PUT", template, handler);

    /// <summary>Maps a PUT route.</summary>
    protected RouteBuilder Put(string template, Func<ElsieContext, ElsieResult> handler) =>
        Map("PUT", template, handler);

    /// <summary>Maps a PUT route.</summary>
    protected RouteBuilder Put(string template, Func<ElsieContext, CancellationToken, Task<ElsieResult>> handler) =>
        Map("PUT", template, handler);

    /// <summary>Maps a PATCH route.</summary>
    protected RouteBuilder Patch(string template, Func<ElsieResult> handler) =>
        Map("PATCH", template, handler);

    /// <summary>Maps a PATCH route.</summary>
    protected RouteBuilder Patch(string template, Func<ElsieContext, ElsieResult> handler) =>
        Map("PATCH", template, handler);

    /// <summary>Maps a PATCH route.</summary>
    protected RouteBuilder Patch(string template, Func<ElsieContext, CancellationToken, Task<ElsieResult>> handler) =>
        Map("PATCH", template, handler);

    /// <summary>Maps a DELETE route.</summary>
    protected RouteBuilder Delete(string template, Func<ElsieResult> handler) =>
        Map("DELETE", template, handler);

    /// <summary>Maps a DELETE route.</summary>
    protected RouteBuilder Delete(string template, Func<ElsieContext, ElsieResult> handler) =>
        Map("DELETE", template, handler);

    /// <summary>Maps a DELETE route.</summary>
    protected RouteBuilder Delete(string template, Func<ElsieContext, CancellationToken, Task<ElsieResult>> handler) =>
        Map("DELETE", template, handler);

    /// <summary>Maps a HEAD route.</summary>
    protected RouteBuilder Head(string template, Func<ElsieResult> handler) =>
        Map("HEAD", template, handler);

    /// <summary>Maps a HEAD route.</summary>
    protected RouteBuilder Head(string template, Func<ElsieContext, ElsieResult> handler) =>
        Map("HEAD", template, handler);

    /// <summary>Maps a HEAD route.</summary>
    protected RouteBuilder Head(string template, Func<ElsieContext, CancellationToken, Task<ElsieResult>> handler) =>
        Map("HEAD", template, handler);

    /// <summary>Maps a OPTIONS route.</summary>
    protected RouteBuilder Options(string template, Func<ElsieResult> handler) =>
        Map("OPTIONS", template, handler);

    /// <summary>Maps a OPTIONS route.</summary>
    protected RouteBuilder Options(string template, Func<ElsieContext, ElsieResult> handler) =>
        Map("OPTIONS", template, handler);

    /// <summary>Maps a OPTIONS route.</summary>
    protected RouteBuilder Options(string template, Func<ElsieContext, CancellationToken, Task<ElsieResult>> handler) =>
        Map("OPTIONS", template, handler);

    // Delegate handlers: any lambda or method group, with parameter binding and return mapping
    // (see docs/endpoints.md). The Func<> overloads above stay for compatibility.

    /// <summary>Maps a GET route.</summary>
    protected RouteBuilder Get(string template, Delegate handler) => Map("GET", template, handler);

    /// <summary>Maps a POST route.</summary>
    protected RouteBuilder Post(string template, Delegate handler) => Map("POST", template, handler);

    /// <summary>Maps a PUT route.</summary>
    protected RouteBuilder Put(string template, Delegate handler) => Map("PUT", template, handler);

    /// <summary>Maps a PATCH route.</summary>
    protected RouteBuilder Patch(string template, Delegate handler) => Map("PATCH", template, handler);

    /// <summary>Maps a DELETE route.</summary>
    protected RouteBuilder Delete(string template, Delegate handler) => Map("DELETE", template, handler);

    /// <summary>Maps a HEAD route.</summary>
    protected RouteBuilder Head(string template, Delegate handler) => Map("HEAD", template, handler);

    /// <summary>Maps a OPTIONS route.</summary>
    protected RouteBuilder Options(string template, Delegate handler) => Map("OPTIONS", template, handler);

    /// <summary>
    /// Begin a path-prefixed group with fluent conventions (metadata, filters, policies). Routes
    /// registered on the returned group inherit the group prefix and conventions.
    /// </summary>
    protected ElsieModuleGroup Group(string prefix) =>
        new(this, CombinePaths(_pathPrefix, prefix));

    /// <summary>Register a handler for an arbitrary HTTP method.</summary>
    protected RouteBuilder Map(string method, string template, Func<ElsieResult> handler)
    {
        ArgumentNullException.ThrowIfNull(handler);
        return Map(method, template, (_, _) => Task.FromResult(handler()));
    }

    /// <summary>Register a handler for an arbitrary HTTP method.</summary>
    protected RouteBuilder Map(string method, string template, Func<ElsieContext, ElsieResult> handler)
    {
        ArgumentNullException.ThrowIfNull(handler);
        return Map(method, template, (ctx, _) => Task.FromResult(handler(ctx)));
    }

    /// <summary>Register a handler for an arbitrary HTTP method.</summary>
    protected RouteBuilder Map(string method, string template, Func<ElsieContext, CancellationToken, Task<ElsieResult>> handler)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(method);
        ArgumentNullException.ThrowIfNull(handler);
        var fullTemplate = CombinePaths(_pathPrefix, template);
        var descriptor = new RouteDescriptor(method, fullTemplate, (ctx, ct) => handler(ctx, ct), this);
        _routes.Add(descriptor);
        return new RouteBuilder(descriptor);
    }

    /// <summary>Register the same handler for multiple HTTP methods.</summary>
    protected RouteBuilder[] MapMethods(IEnumerable<string> methods, string template, Func<ElsieResult> handler)
    {
        ArgumentNullException.ThrowIfNull(handler);
        return MapMethods(methods, template, (_, _) => Task.FromResult(handler()));
    }

    /// <summary>Register the same handler for multiple HTTP methods.</summary>
    protected RouteBuilder[] MapMethods(IEnumerable<string> methods, string template, Func<ElsieContext, ElsieResult> handler)
    {
        ArgumentNullException.ThrowIfNull(handler);
        return MapMethods(methods, template, (ctx, _) => Task.FromResult(handler(ctx)));
    }

    /// <summary>Register the same handler for multiple HTTP methods.</summary>
    protected RouteBuilder[] MapMethods(
        IEnumerable<string> methods,
        string template,
        Func<ElsieContext, CancellationToken, Task<ElsieResult>> handler)
    {
        ArgumentNullException.ThrowIfNull(methods);
        ArgumentNullException.ThrowIfNull(handler);
        return methods.Select(m => Map(m, template, handler)).ToArray();
    }

    /// <summary>Register a bound delegate handler for an arbitrary HTTP method.</summary>
    protected RouteBuilder Map(string method, string template, Delegate handler) =>
        new(AddRoute(method, template, handler, prefix: null, metadata: null, filters: null));

    /// <summary>Register the same bound delegate handler for multiple HTTP methods.</summary>
    protected RouteBuilder[] MapMethods(IEnumerable<string> methods, string template, Delegate handler)
    {
        ArgumentNullException.ThrowIfNull(methods);
        ArgumentNullException.ThrowIfNull(handler);
        return methods.Select(m => Map(m, template, handler)).ToArray();
    }

    /// <summary>Creates, binds and stores a route descriptor for a delegate handler.</summary>
    internal RouteDescriptor AddRoute(
        string method,
        string template,
        Delegate handler,
        string? prefix,
        IReadOnlyList<object>? metadata,
        IReadOnlyList<Endpoints.IElsieEndpointFilter>? filters)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(method);
        ArgumentNullException.ThrowIfNull(handler);
        var fullTemplate = CombinePaths(prefix ?? _pathPrefix, template);
        var descriptor = new RouteDescriptor(
            method,
            fullTemplate,
            static (_, _) => Task.FromResult(ElsieResult.NoContent()),
            this);
        RouteSourceInfo.Capture(descriptor, handler);
        descriptor.Handler = Endpoints.ElsieEndpointHandlerFactory.Create(handler, descriptor.Method, descriptor);

        if (metadata is not null)
        {
            foreach (var item in metadata)
            {
                if (item is Endpoints.ElsieTagMetadata tag)
                {
                    descriptor.AddTags([tag.Tag]);
                }
                else
                {
                    descriptor.AddMetadata(item);
                }
            }
        }

        if (filters is not null)
        {
            foreach (var filter in filters)
            {
                descriptor.AddFilter(filter);
            }
        }

        _routes.Add(descriptor);
        return descriptor;
    }

    internal static string NormalizePrefix(string prefix)
    {
        if (string.IsNullOrWhiteSpace(prefix) || prefix == "/")
        {
            return string.Empty;
        }

        var normalized = RouteDescriptor.NormalizeTemplate(prefix);
        return normalized == "/" ? string.Empty : normalized;
    }

    internal static string CombinePaths(string prefix, string template)
    {
        var normalizedTemplate = RouteDescriptor.NormalizeTemplate(template);
        if (string.IsNullOrEmpty(prefix))
        {
            return normalizedTemplate;
        }

        if (normalizedTemplate == "/")
        {
            return prefix;
        }

        return prefix.TrimEnd('/') + normalizedTemplate;
    }
}
