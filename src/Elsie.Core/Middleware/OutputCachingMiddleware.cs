using Elsie.Endpoints;

namespace Elsie.Middleware;

/// <summary>
/// Opt-in output cache middleware. Caches successful buffered GET/HEAD responses keyed by
/// method + route path + query string + <c>Accept-Encoding</c> plus any endpoint
/// <see cref="ElsieOutputCachePolicy"/> query/header variations. Honors
/// <c>Cache-Control: no-store</c>/<c>no-cache</c> on the request and the response, composes with
/// <see cref="ElsieResultConditionalGetExtensions.WithETag"/> for 304 responses, carries
/// invalidation tags (<see cref="IOutputCacheStore.RemoveByTagAsync"/>) and stores entries in
/// <see cref="IOutputCacheStore"/>.
/// </summary>
public sealed class OutputCachingMiddleware : IElsieMiddleware
{
    private static readonly ElsieOutputCachePolicy DefaultPolicy = new();

    private readonly ElsieOutputCachingOptions _options;
    private readonly IOutputCacheStore _store;

    /// <summary>Create the middleware with a private in-memory store (DI; see <c>AddOutputCaching</c>).</summary>
    public OutputCachingMiddleware(ElsieOutputCachingOptions options)
        : this(options, new InMemoryOutputCacheStore(options))
    {
    }

    /// <summary>Create the middleware over a shared <see cref="IOutputCacheStore"/>.</summary>
    public OutputCachingMiddleware(ElsieOutputCachingOptions options, IOutputCacheStore store)
    {
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _store = store ?? throw new ArgumentNullException(nameof(store));
    }

    /// <inheritdoc />
    public async Task InvokeAsync(ElsieContext context, ElsieMiddlewareDelegate next)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(next);

        var method = context.Request.Method;
        if (method is not ("GET" or "HEAD"))
        {
            await next(context).ConfigureAwait(false);
            return;
        }

        // Request-level Cache-Control: no-store / no-cache means the response must not be
        // served from (or stored into) the cache.
        // Requests carrying credentials are per-user responses and are never shared or stored
        // under the default key. Authorization is required to bypass shared caches by
        // RFC 9111 §3.5; Cookie is skipped for the same privacy reason.
        if (context.Request.GetHeader("Authorization") is not null ||
            context.Request.GetHeader("Cookie") is not null ||
            IsNoStoreOrNoCache(context.Request.GetHeader("Cache-Control")))
        {
            await next(context).ConfigureAwait(false);
            return;
        }

        var policy = context.Endpoint?.GetMetadata<ElsieOutputCachePolicy>() ?? DefaultPolicy;
        var tags = CollectTags(context.Endpoint, policy);
        var key = BuildKey(context, method, policy);

        var cached = await _store.GetAsync(key, context.DispatchCancellationToken).ConfigureAwait(false);
        if (cached is not null)
        {
            if (DateTimeOffset.UtcNow - cached.StoredAt <= policy.Duration)
            {
                context.Result = cached.ToResult().EvaluateConditional(context.Request);
                return;
            }

            await _store.RemoveAsync(key, context.DispatchCancellationToken).ConfigureAwait(false);
        }

        await next(context).ConfigureAwait(false);

        var result = context.Result;
        if (result is null || !IsCacheable(result))
        {
            return;
        }

        var entry = ElsieOutputCacheEntry.FromResult(result, tags, DateTimeOffset.UtcNow);
        await _store.SetWithTtlAsync(key, entry, policy.Duration, context.DispatchCancellationToken).ConfigureAwait(false);
    }

    private static IReadOnlyList<string> CollectTags(Routing.RouteDescriptor? endpoint, ElsieOutputCachePolicy policy)
    {
        var tags = new List<string>(policy.Tags);
        if (endpoint is not null)
        {
            foreach (var metadata in endpoint.GetMetadataOfType<ElsieOutputCacheTagMetadata>())
            {
                if (!tags.Contains(metadata.Tag, StringComparer.OrdinalIgnoreCase))
                {
                    tags.Add(metadata.Tag);
                }
            }
        }

        return tags;
    }

    /// <summary>Cache key: method + path + query + Accept-Encoding + policy query/header variations.</summary>
    private static string BuildKey(ElsieContext context, string method, ElsieOutputCachePolicy policy)
    {
        var builder = new System.Text.StringBuilder();
        builder.Append(method).Append('\n')
            .Append(context.Request.Path).Append('\n')
            .Append(context.Request.QueryString).Append('\n')
            .Append(context.Request.GetHeader("Accept-Encoding") ?? string.Empty);

        foreach (var key in policy.QueryKeys)
        {
            builder.Append('\n')
                .Append("q:").Append(key.ToLowerInvariant()).Append('=')
                .Append(GetQueryValue(context.Request.QueryString, key) ?? string.Empty);
        }

        foreach (var header in policy.Headers)
        {
            builder.Append('\n')
                .Append("h:").Append(header.ToLowerInvariant()).Append('=')
                .Append(context.Request.GetHeader(header) ?? string.Empty);
        }

        return builder.ToString();
    }

    private static string? GetQueryValue(string queryString, string name)
    {
        if (string.IsNullOrEmpty(queryString))
        {
            return null;
        }

        var raw = queryString.TrimStart('?');
        foreach (var pair in raw.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var eq = pair.IndexOf('=');
            var key = eq >= 0 ? pair[..eq] : pair;
            if (Uri.UnescapeDataString(key.Replace('+', ' ')).Equals(name, StringComparison.OrdinalIgnoreCase))
            {
                return eq >= 0 ? Uri.UnescapeDataString(pair[(eq + 1)..].Replace('+', ' ')) : string.Empty;
            }
        }

        return null;
    }

    private static bool IsNoStoreOrNoCache(string? cacheControl)
    {
        if (string.IsNullOrWhiteSpace(cacheControl))
        {
            return false;
        }

        foreach (var raw in cacheControl.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            var directive = raw.Split('=', 2)[0].Trim();
            if (directive.Equals("no-store", StringComparison.OrdinalIgnoreCase) ||
                directive.Equals("no-cache", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>A response is cacheable when it is a buffered 200 with no no-store/no-cache.</summary>
    private static bool IsCacheable(ElsieResult result)
    {
        if (result.StatusCode != 200 || result.Body is null || result.BodyWriter is not null)
        {
            return false;
        }

        if (result.WebSocketHandler is not null)
        {
            return false;
        }

        // A response that sets a cookie is per-user: replaying it from a shared cache
        // would hand one client's cookie to another. Never cache cookie-setting responses.
        if (result.Headers.Contains("Set-Cookie"))
        {
            return false;
        }

        return !IsNoStoreOrNoCache(result.Headers.GetSingle("Cache-Control"));
    }
}

/// <summary>First-wins header value for a single-valued header (used by the cache middleware).</summary>
internal static class ElsieHeadersCacheExtensions
{
    public static string? GetSingle(this ElsieHeaders headers, string name)
    {
        if (headers.TryGetValues(name, out var values) && values.Count > 0)
        {
            return values[0];
        }

        return null;
    }
}
