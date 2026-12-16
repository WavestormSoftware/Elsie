using Elsie.Middleware;
using Elsie.Routing;

namespace Elsie;

/// <summary>
/// Host-agnostic route dispatch: route lookup → middleware pipeline → handler.
/// Route values are populated right after lookup so middleware can bind route parameters;
/// exceptions are mapped by the terminal <see cref="ElsieExceptionHandlerMiddleware"/>.
/// The dispatcher runs the pipeline only — no legacy before/after hooks.
/// </summary>
public sealed class ElsieDispatcher
{
    private static readonly IReadOnlyDictionary<string, string> EmptyRouteValues =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

    private readonly RouteTable _routes;
    private readonly ElsieMiddlewarePipeline _applicationPipeline;
    private readonly ElsieOptions _options;

    /// <summary>Initializes a new instance of the ElsieDispatcher class.</summary>
    public ElsieDispatcher(
        RouteTable routes,
        ElsieMiddlewarePipeline applicationPipeline,
        ElsieOptions options)
    {
        _routes = routes ?? throw new ArgumentNullException(nameof(routes));
        _applicationPipeline = applicationPipeline ?? throw new ArgumentNullException(nameof(applicationPipeline));
        _options = options ?? throw new ArgumentNullException(nameof(options));
    }

    /// <summary>Dispatch async.</summary>
    public async Task<ElsieDispatchResult> DispatchAsync(
        ElsieRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var response = new ElsieResponse();
        var context = new ElsieContext(
            request,
            response,
            EmptyRouteValues,
            _options.JsonSerializerOptions,
            _routes,
            _options.MaxBindBodySize,
            _options.MaxFormFileBytes,
            _options.MaxFormFiles,
            _options.MultipartMemoryThresholdBytes);

        CancellationToken ct;
        CancellationTokenSource? linked = null;
        if (cancellationToken.CanBeCanceled && request.RequestAborted.CanBeCanceled)
        {
            linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, request.RequestAborted);
            ct = linked.Token;
        }
        else if (cancellationToken.CanBeCanceled)
        {
            ct = cancellationToken;
        }
        else
        {
            ct = request.RequestAborted;
        }

        context.DispatchCancellationToken = ct;

        // Route lookup happens BEFORE the pipeline so middleware sees populated RouteValues
        // (e.g. {tenant} bindings). Middleware may still short-circuit or override the outcome.
        var lookup = _routes.Lookup(request.Method, request.Path);
        var match = lookup.Status == RouteLookupStatus.Matched ? lookup.Match! : null;
        if (match is not null)
        {
            context.RouteValues = match.RouteValues;
            context.Endpoint = match.Route;
            request.RouteTemplate = match.Route.Template;
        }

        try
        {
            await _applicationPipeline.InvokeAsync(context, TerminalAsync(context, match), ct).ConfigureAwait(false);
        }
        finally
        {
            linked?.Dispose();
        }

        if (context.Result is not null)
        {
            return ElsieDispatchResult.Handled(context.Result, response);
        }

        return lookup.Status switch
        {
            RouteLookupStatus.MethodNotAllowed => ElsieDispatchResult.MethodNotAllowed(lookup.AllowedMethods),
            RouteLookupStatus.NotImplemented => ElsieDispatchResult.NotImplemented(),
            _ => ElsieDispatchResult.NotFound()
        };
    }

    /// <summary>Resolve the matched route template without dispatching (host tracing/logging).</summary>
    internal string? ResolveRouteTemplate(string method, string path)
    {
        var lookup = _routes.Lookup(method, path);
        return lookup.Status == RouteLookupStatus.Matched ? lookup.Match!.Route.Template : null;
    }

    /// <summary>
    /// Terminal pipeline step: module middleware (if any) wrapped around the route handler.
    /// Leaves <see cref="ElsieContext.Result"/> null when the route did not match (404 / 405 outcome).
    /// The handler is invoked with the CURRENT <see cref="ElsieContext.DispatchCancellationToken"/>
    /// (read at invocation time) so request-scoped middleware (e.g. the request-deadline gate) can
    /// swap in a deadline-linked token that still observes the host's <see cref="ElsieRequest.RequestAborted"/>.
    /// </summary>
    private ElsieMiddlewareDelegate TerminalAsync(ElsieContext context, RouteMatch? match)
    {
        if (match is null)
        {
            return static _ => Task.CompletedTask;
        }

        var moduleMiddleware = match.Route.Module?.Middleware;
        var route = match.Route;

        var hasFilters = route.Filters.Count > 0;

        return async ctx =>
        {
            var ct = ctx.DispatchCancellationToken;

            async Task<ElsieResult> InvokeHandlerAsync() => hasFilters
                ? await Elsie.Endpoints.ElsieEndpointFilterPipeline.InvokeAsync(route, ctx, ct).ConfigureAwait(false)
                : await route.Handler(ctx, ct).ConfigureAwait(false);

            if (moduleMiddleware is { Count: > 0 })
            {
                await moduleMiddleware.InvokeAsync(
                    ctx,
                    async handlerCtx => handlerCtx.Result = await InvokeHandlerAsync().ConfigureAwait(false),
                    ct).ConfigureAwait(false);
            }
            else
            {
                ctx.Result = await InvokeHandlerAsync().ConfigureAwait(false);
            }
        };
    }
}
