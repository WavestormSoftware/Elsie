using Elsie.Middleware;
using Elsie.Routing;

namespace Elsie.Cors;

/// <summary>
/// CORS middleware: handles OPTIONS preflight (short-circuit 204 + allow headers) and applies
/// <c>Access-Control-Allow-*</c> headers to actual responses on the way out, including 404/405/500
/// responses. The policy comes from the endpoint's <c>RequireCors(...)</c> metadata, the route's
/// <c>WithCors(...)</c> item, or the application default policy.
/// Registered with <see cref="ElsieCorsPipelineExtensions.UseElsieCors"/> (or DI + <c>Use&lt;T&gt;</c>).
/// </summary>
public sealed class ElsieCorsMiddleware : IElsieMiddleware
{
    private readonly ElsieCorsApplier _applier;
    private readonly ElsieCorsOptions _options;
    private readonly RouteTable _routes;

    /// <summary>Create the middleware (resolved from DI; see <c>AddElsieCors</c>).</summary>
    internal ElsieCorsMiddleware(
        ElsieCorsOptions options,
        ElsieCorsConfigRelay relay,
        RouteTable routes,
        ElsieCorsApplier applier)
    {
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _ = relay ?? throw new ArgumentNullException(nameof(relay)); // keep config reload forwarding live
        _routes = routes ?? throw new ArgumentNullException(nameof(routes));
        _applier = applier ?? throw new ArgumentNullException(nameof(applier));
    }

    /// <inheritdoc />
    public async Task InvokeAsync(ElsieContext context, ElsieMiddlewareDelegate next)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(next);

        var origin = context.Request.GetHeader("Origin");
        var isPreflight = !string.IsNullOrEmpty(origin) &&
                          context.Request.Method.Equals("OPTIONS", StringComparison.OrdinalIgnoreCase) &&
                          !string.IsNullOrEmpty(context.Request.GetHeader("Access-Control-Request-Method"));

        if (isPreflight)
        {
            context.Result = BuildPreflightResult(context, origin!);
            return;
        }

        await next(context).ConfigureAwait(false);

        if (string.IsNullOrEmpty(origin))
        {
            return;
        }

        if (context.Result is null)
        {
            // No handler matched. Let the host build the 404/405 response, but add CORS headers
            // to the same shape when the origin is allowed.
            var error = BuildErrorResult(context);
            var withCors = _applier.Apply(context, error);
            if (!ReferenceEquals(withCors, error))
            {
                context.Result = withCors;
            }

            return;
        }

        context.Result = _applier.Apply(context, context.Result);
    }

    private ElsieResult BuildErrorResult(ElsieContext context)
    {
        var lookup = _routes.Lookup(context.Request.Method, context.Request.Path);
        if (lookup.Status == RouteLookupStatus.NotImplemented)
        {
            return ElsieResult.Problem(
                501,
                "Not Implemented",
                "The request method is not supported by this server.");
        }

        if (lookup.Status == RouteLookupStatus.MethodNotAllowed)
        {
            var allow = string.Join(", ", lookup.AllowedMethods);
            var problem = ElsieResult.Problem(405, "Method Not Allowed", $"Allowed: {allow}");
            return problem.WithHeader("Allow", allow);
        }

        return ElsieResult.NotFound();
    }

    private ElsieResult BuildPreflightResult(ElsieContext ctx, string origin)
    {
        var requestMethod = ctx.Request.GetHeader("Access-Control-Request-Method");
        var requestHeaders = ctx.Request.GetHeader("Access-Control-Request-Headers");
        var policy = ResolvePreflightPolicy(ctx, requestMethod);

        var result = ElsieResult.NoContent();
        if (ElsieCorsEvaluator.TryBuildPreflightHeaders(
                policy,
                origin,
                requestMethod,
                string.IsNullOrEmpty(requestHeaders) ? null : requestHeaders,
                out var headers))
        {
            result = ElsieCorsHeaders.Apply(result, headers);
        }

        // The preflight result depends on Origin and the Access-Control-Request-* headers.
        return ElsieCorsHeaders.WithVary(
            result,
            "Origin",
            "Access-Control-Request-Method",
            "Access-Control-Request-Headers");
    }

    private ElsieCorsPolicy ResolvePreflightPolicy(ElsieContext context, string? requestMethod)
    {
        RouteDescriptor? route = null;
        if (!string.IsNullOrEmpty(requestMethod))
        {
            var lookup = _routes.Lookup(requestMethod!, context.Request.Path);
            if (lookup.Status == RouteLookupStatus.Matched)
            {
                route = lookup.Match!.Route;
            }
        }

        route ??= context.Endpoint;
        return ElsieCorsPolicyResolver.Resolve(_options, route);
    }
}

/// <summary>Pipeline registration helpers for CORS middleware.</summary>
public static class ElsieCorsPipelineExtensions
{
    /// <summary>Register <see cref="ElsieCorsMiddleware"/> (resolved per request from DI).</summary>
    public static ElsieMiddlewarePipeline UseElsieCors(this ElsieMiddlewarePipeline pipeline)
    {
        ArgumentNullException.ThrowIfNull(pipeline);
        return pipeline.Use<ElsieCorsMiddleware>();
    }
}
