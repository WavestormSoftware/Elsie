namespace Elsie;

/// <summary>
/// A lazily executed result that can build its <see cref="ElsieResult"/> from the current
/// request (app JSON options, request path, trace id). Return one from a route handler, or
/// produce one with <see cref="ElsieResults"/>.
/// </summary>
public interface IElsieResult
{
    /// <summary>Materialize the response for <paramref name="context"/>.</summary>
    Task<ElsieResult> ExecuteAsync(ElsieContext context, CancellationToken cancellationToken = default);
}

/// <summary>
/// Factory helpers for <see cref="IElsieResult"/>. Unlike <see cref="ElsieResult"/> statics,
/// these serialize with the request's app JSON options (<see cref="ElsieContext.JsonSerializerOptions"/>).
/// </summary>
public static class ElsieResults
{
    /// <summary>200 with no body.</summary>
    public static IElsieResult Ok() => Status(200);

    /// <summary>200 with a JSON body.</summary>
    public static IElsieResult Ok<T>(T value) => Json(value, 200);

    /// <summary>201 with an optional JSON body and optional <c>Location</c> header.</summary>
    public static IElsieResult Created<T>(T value, string? location = null) =>
        new LambdaResult((ctx, _) =>
        {
            var result = ctx.Json(value, 201);
            return Task.FromResult(location is null ? result : result.WithHeader("Location", location));
        });

    /// <summary>
    /// 201 whose <c>Location</c> comes from a named route (built with <c>ctx.UrlFor</c>) and an
    /// optional JSON body.
    /// </summary>
    public static IElsieResult CreatedAt(string routeName, object? routeValues = null, object? body = null) =>
        new LambdaResult((ctx, _) =>
        {
            var location = ctx.UrlFor(routeName, routeValues);
            var result = body is null ? ElsieResult.Status(201) : ctx.Json(body, 201);
            return Task.FromResult(result.WithHeader("Location", location));
        });

    /// <summary>Redirect (302, or 301 when <paramref name="permanent"/>) to a named route.</summary>
    public static IElsieResult RedirectTo(string routeName, object? routeValues = null, bool permanent = false) =>
        new LambdaResult((ctx, _) =>
            Task.FromResult(ElsieResult.Redirect(ctx.UrlFor(routeName, routeValues), permanent)));

    /// <summary>201 with an optional <c>Location</c> header and no body.</summary>
    public static IElsieResult Created(string? location = null)
    {
        var result = ElsieResult.Status(201);
        return new LambdaResult((_, _) => Task.FromResult(
            location is null ? result : result.WithHeader("Location", location)));
    }

    /// <summary>202 with an optional JSON body and optional <c>Location</c> header.</summary>
    public static IElsieResult Accepted<T>(T value, string? location = null) =>
        new LambdaResult((ctx, _) =>
        {
            var result = ctx.Json(value, 202);
            return Task.FromResult(location is null ? result : result.WithHeader("Location", location));
        });

    /// <summary>204 No Content.</summary>
    public static IElsieResult NoContent() => Status(204);

    /// <summary>304 Not Modified.</summary>
    public static IElsieResult NotModified() => Status(304);

    /// <summary>Any status code with no body.</summary>
    public static IElsieResult Status(int statusCode) =>
        new LambdaResult((_, _) => Task.FromResult(ElsieResult.Status(statusCode)));

    /// <summary>404 with no body.</summary>
    public static IElsieResult NotFound() => Status(404);

    /// <summary>404 with a JSON body.</summary>
    public static IElsieResult NotFound<T>(T value) => Json(value, 404);

    /// <summary>400 with no body.</summary>
    public static IElsieResult BadRequest() => Status(400);

    /// <summary>400 with a JSON body.</summary>
    public static IElsieResult BadRequest<T>(T value) => Json(value, 400);

    /// <summary>401 with no body.</summary>
    public static IElsieResult Unauthorized() => Status(401);

    /// <summary>403 with no body.</summary>
    public static IElsieResult Forbid() => Status(403);

    /// <summary>409 with no body.</summary>
    public static IElsieResult Conflict() => Status(409);

    /// <summary>409 with a JSON body.</summary>
    public static IElsieResult Conflict<T>(T value) => Json(value, 409);

    /// <summary>422 with no body.</summary>
    public static IElsieResult UnprocessableEntity() => Status(422);

    /// <summary>422 with a JSON body.</summary>
    public static IElsieResult UnprocessableEntity<T>(T value) => Json(value, 422);

    /// <summary>RFC 7807-style problem response (uses request JSON options + instance/traceId).</summary>
    public static IElsieResult Problem(int statusCode, string title, string? detail = null) =>
        new LambdaResult((ctx, _) => Task.FromResult(ctx.Problem(statusCode, title, detail)));

    /// <summary>400 problem+json with an <c>errors</c> object.</summary>
    public static IElsieResult ValidationProblem(IReadOnlyDictionary<string, string[]> errors, string? detail = null) =>
        new LambdaResult((ctx, _) => Task.FromResult(ElsieResult.ValidationProblem(
            errors,
            detail,
            ctx.JsonSerializerOptions)));

    /// <summary><c>text/plain</c> body.</summary>
    public static IElsieResult Text(string text, int statusCode = 200) =>
        new LambdaResult((_, _) => Task.FromResult(ElsieResult.Text(text, statusCode)));

    /// <summary>JSON body serialized with the request's app JSON options.</summary>
    public static IElsieResult Json<T>(T value, int statusCode = 200) =>
        new LambdaResult((ctx, _) => Task.FromResult(ctx.Json(value, statusCode)));

    /// <summary>Buffered payload with an explicit content type.</summary>
    public static IElsieResult Bytes(ReadOnlyMemory<byte> bytes, string contentType, int statusCode = 200) =>
        new LambdaResult((_, _) => Task.FromResult(ElsieResult.Bytes(bytes, contentType, statusCode)));

    /// <summary>Buffered file payload with optional download name.</summary>
    public static IElsieResult File(
        ReadOnlyMemory<byte> bytes,
        string contentType,
        string? downloadName = null,
        int statusCode = 200) =>
        new LambdaResult((_, _) => Task.FromResult(ElsieResult.File(bytes, contentType, downloadName, statusCode)));

    /// <summary>
    /// Stream a file from disk with <c>Accept-Ranges: bytes</c>, strong <c>ETag</c>,
    /// <c>Last-Modified</c>, conditional <c>If-None-Match</c>/<c>If-Modified-Since</c> → 304,
    /// single <c>Range</c> → 206 (unsatisfiable → 416 with <c>Content-Range: bytes */length</c>),
    /// and <c>If-Range</c> validation. Content type is inferred from the extension when omitted.
    /// </summary>
    public static IElsieResult File(string path, string? contentType = null, string? downloadName = null) =>
        new LambdaResult((ctx, _) => Task.FromResult(
            ElsieFileResult.Create(path, contentType, downloadName, ctx.Request)));

    /// <summary>Streamed payload.</summary>
    public static IElsieResult Stream(Func<Stream, CancellationToken, Task> writer, string contentType, int statusCode = 200) =>
        new LambdaResult((_, _) => Task.FromResult(ElsieResult.Stream(writer, contentType, statusCode)));

    /// <summary>Redirect (302 by default, 301 when permanent).</summary>
    public static IElsieResult Redirect(string location, bool permanent = false) =>
        new LambdaResult((_, _) => Task.FromResult(ElsieResult.Redirect(location, permanent)));

    /// <summary>
    /// Content negotiation: choose one of the offered (media type, builder) pairs from the request
    /// Accept header (q-values and specificity; no Accept header picks the first). Adds
    /// <c>Vary: Accept</c> and returns 406 problem+json when nothing is acceptable. The builder
    /// should produce a result with the matching content type (<see cref="Json{T}"/>, <see cref="Text"/>,
    /// <see cref="Bytes"/>).
    /// </summary>
    public static IElsieResult Negotiate(params (string MediaType, Func<ElsieContext, ElsieResult> Build)[] representations)
    {
        ArgumentNullException.ThrowIfNull(representations);
        if (representations.Length == 0)
        {
            throw new ArgumentException("At least one representation is required.", nameof(representations));
        }

        return new LambdaResult((ctx, _) =>
        {
            var offered = representations.Select(static r => r.MediaType).ToArray();
            if (!ElsieAcceptNegotiation.TrySelectBest(ctx.Request.GetHeader("Accept"), offered, out var selected) ||
                selected is null)
            {
                var problem = ElsieResult.Problem(406, "Not Acceptable", "None of the requested media types are available.")
                    .WithAddedHeader("Vary", "Accept");
                return Task.FromResult(problem);
            }

            var builder = representations.First(r => string.Equals(r.MediaType, selected, StringComparison.Ordinal));
            return Task.FromResult(ElsieAcceptNegotiation.WithVaryAccept(builder.Build(ctx)));
        });
    }

    private sealed class LambdaResult(Func<ElsieContext, CancellationToken, Task<ElsieResult>> execute) : IElsieResult
    {
        public Task<ElsieResult> ExecuteAsync(ElsieContext context, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(context);
            return execute(context, cancellationToken);
        }
    }
}

/// <summary>Maps handler return values onto <see cref="ElsieResult"/>.</summary>
internal static class ElsieEndpointResultMapper
{
    public static async Task<ElsieResult> ToResultAsync(object? value, ElsieContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        switch (value)
        {
            case null:
                if (context.Result is { } existing)
                {
                    return ApplyNegotiation(context, existing);
                }

                return Fresh(context, ElsieResult.NoContent());
            case ElsieResult direct:
                return ApplyNegotiation(context, direct);
            case IElsieResult lazy:
                return ApplyNegotiation(
                    context,
                    await lazy.ExecuteAsync(context, context.DispatchCancellationToken).ConfigureAwait(false));
            case string text:
                return Fresh(context, ElsieResult.Text(text));
            default:
                return Fresh(context, context.Json(value));
        }
    }

    /// <summary>Synchronous result mapping for handlers whose binders, invoker and return value complete inline.</summary>
    public static ElsieResult ToResultSync(object? value, ElsieContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        switch (value)
        {
            case null:
                if (context.Result is { } existing)
                {
                    return ApplyNegotiation(context, existing);
                }

                return Fresh(context, ElsieResult.NoContent());
            case ElsieResult direct:
                return ApplyNegotiation(context, direct);
            case string text:
                return Fresh(context, ElsieResult.Text(text));
            default:
                return Fresh(context, context.Json(value));
        }
    }

    private static ElsieResult ApplyNegotiation(ElsieContext context, ElsieResult result) =>
        context.AutomaticContentNegotiation
            ? ElsieAcceptNegotiation.Apply(context.Request, result)
            : result;

    private static ElsieResult Fresh(ElsieContext context, ElsieResult result)
    {
        result.Fresh = true;
        return context.AutomaticContentNegotiation
            ? ElsieAcceptNegotiation.ApplyFresh(context.Request, result)
            : result;
    }

    internal delegate ElsieResult SyncResultMapper(object? value, ElsieContext context);

    private static readonly System.Reflection.MethodInfo s_mapJsonMethod =
        typeof(ElsieEndpointResultMapper).GetMethod(
            nameof(MapJson),
            System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)!;

    internal static SyncResultMapper? CreateSyncMapper(Type returnType)
    {
        if (returnType == typeof(void))
        {
            return MapVoid;
        }

        if (returnType == typeof(string))
        {
            return MapString;
        }

        if (returnType == typeof(ElsieResult))
        {
            return MapDirect;
        }

        if (returnType == typeof(object) ||
            typeof(IElsieResult).IsAssignableFrom(returnType) ||
            returnType.IsInterface ||
            returnType.IsAbstract)
        {
            return null;
        }

        return (SyncResultMapper)Delegate.CreateDelegate(
            typeof(SyncResultMapper),
            s_mapJsonMethod.MakeGenericMethod(returnType));
    }

    private static ElsieResult MapVoid(object? value, ElsieContext context) =>
        context.Result is { } existing
            ? ApplyNegotiation(context, existing)
            : Fresh(context, ElsieResult.NoContent());

    private static ElsieResult MapString(object? value, ElsieContext context) =>
        value is null
            ? MapVoid(value, context)
            : Fresh(context, ElsieResult.Text((string)value));

    private static ElsieResult MapDirect(object? value, ElsieContext context) =>
        value is null
            ? MapVoid(value, context)
            : ApplyNegotiation(context, (ElsieResult)value);

    private static ElsieResult MapJson<T>(object? value, ElsieContext context) =>
        value is null
            ? MapVoid(value, context)
            : Fresh(context, context.Json((T)value));
}
