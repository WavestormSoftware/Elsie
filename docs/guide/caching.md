# Caching

## What you will learn

- Cache computed values with `IElsieCache` and `ctx.Cache()`.
- Use stampede-safe `GetOrCreateAsync`, TTLs, and tag invalidation.
- Cache complete GET responses with the output cache middleware.
- Know when to move from the in-memory defaults to Redis.

## A complete cached catalog

The application cache stores typed values serialized with `System.Text.Json`. The output cache
stores complete HTTP responses for GET and HEAD.

```csharp
using Elsie;
using Elsie.Caching;
using Elsie.Endpoints;
using Elsie.Middleware;
using Elsie.Web;
using Microsoft.Extensions.DependencyInjection;

ElsieApp.Create(args)
    .Configure(o => o.ScanEntryAssembly = false)
    .Cache(o =>
    {
        o.MaxEntries = 10_000;
        o.MaxBytes = 64L * 1024 * 1024;
        o.DefaultTtl = TimeSpan.FromMinutes(5);
        o.CleanupInterval = TimeSpan.FromMinutes(1);
    })
    .UseOutputCaching()
    .Module<CatalogModule>()
    .Run();

public sealed record Product(int Id, string Name, decimal Price);

public sealed class CatalogModule : ElsieModule
{
    private static readonly IReadOnlyDictionary<int, Product> Products =
        new Dictionary<int, Product>
        {
            [1] = new(1, "Notebook", 12.50m),
            [2] = new(2, "Pen", 2.25m),
        };

    public CatalogModule()
    {
        Get("/products/{id:int}", async (int id, ElsieContext ctx, CancellationToken ct) =>
        {
            var cache = ctx.Cache();
            var product = await cache.GetOrCreateAsync(
                $"product:{id}",
                async token =>
                {
                    await Task.Delay(20, token); // stand-in for a database call
                    return Products.GetValueOrDefault(id);
                },
                TimeSpan.FromMinutes(10),
                tags: ["products", $"product:{id}"],
                cancellationToken: ct);

            return product is null
                ? ElsieResults.Problem(404, "Not Found", "Product not found.")
                : ElsieResults.Ok(product);
        });

        Get("/catalog", () => Products.Values.OrderBy(p => p.Id).ToArray())
            .WithOutputCache(p =>
            {
                p.Duration = TimeSpan.FromSeconds(30);
                p.VaryByQuery("page").VaryByHeader("Accept-Language").Tag("catalog");
            });

        Delete("/admin/catalog/cache", async (ElsieContext ctx, CancellationToken ct) =>
        {
            await ctx.Cache().RemoveByTagAsync("products", ct);
            var outputCache = ctx.GetRequiredService<IOutputCacheStore>();
            await outputCache.RemoveByTagAsync("catalog", ct);
            return ElsieResults.NoContent();
        });
    }
}
```

`GetOrCreateAsync` is stampede-safe: concurrent callers for the same key run the factory once, and
the others wait for the result. If the factory throws, the next caller can retry. Values are
serialized, so each read returns a fresh object graph and the same API works with Redis.

## Application cache behavior

- `GetAsync<T>(key)`, `SetAsync(key, value, ttl, tags)`, `RemoveAsync(key)`, and
  `RemoveByTagAsync(tag)` are all asynchronous and accept a cancellation token.
- A missing or non-positive TTL uses `ElsieCacheOptions.DefaultTtl`; an explicitly non-positive
  TTL passed to `SetAsync` throws `ArgumentOutOfRangeException`.
- The in-memory cache is bounded by entry count (`MaxEntries`, default 10,000) and serialized bytes
  (`MaxBytes`, default 64 MiB). It evicts least-recently-used entries and runs a cleanup sweep on
  `CleanupInterval`.
- Tags are case-insensitive. `RemoveByTagAsync("products")` removes only entries that carry that
  tag.
- The default cache is **per server**. Two instances do not share entries.

## Output caching

`UseOutputCaching()` caches successful buffered GET and HEAD responses keyed by method, route,
query string, and `Accept-Encoding`, plus any `VaryByQuery` or `VaryByHeader` variations from the
endpoint policy.

- `Cache-Control: no-store` or `no-cache` on the request or response bypasses the cache.
- Requests with a `Cookie` or `Authorization` header are not served from or stored in the cache,
  and responses that set cookies are never cached.
- A cached ETag works with `If-None-Match` to return **304 Not Modified**.
- Invalidate entries by tag with `IOutputCacheStore.RemoveByTagAsync(tag)` or by registering tags
  on the endpoint policy. `WithOutputCacheTag("tag")` attaches tags without replacing the policy.
- The in-memory output cache defaults to 1,024 entries and 64 MiB.

Do not put secrets or per-user responses into a shared output cache. Even with the middleware's
cookie and authorization bypasses, private data belongs in a separate route or in the application
cache with explicit keys.

## Redis for multiple servers

For more than one server, add `Elsie.Extensions.Redis` and share one `IConnectionMultiplexer`
across sessions, the application cache, and the output cache:

```csharp
using Elsie;
using Elsie.Extensions.Redis;
using Elsie.Middleware;
using Elsie.Web;
using Microsoft.Extensions.DependencyInjection;
using StackExchange.Redis;

var connectionString = Environment.GetEnvironmentVariable("REDIS") ?? "localhost:6379";
var redis = await ConnectionMultiplexer.ConnectAsync(connectionString);

ElsieApp.Create(args)
    .Services(s =>
    {
        // Registers IElsieCache, IOutputCacheStore, and the Redis app-session store.
        s.AddElsieRedis(redis, o =>
        {
            o.KeyPrefix = "myapp:";
            o.OperationTimeoutMilliseconds = 150;
            o.UseInMemoryFallback = true; // optional fail-soft local fallback
        });
        s.AddOutputCaching();
        s.AddElsieSession();
    })
    .UseOutputCaching()
    .Run();
```

Every Redis operation is bounded by `OperationTimeoutMilliseconds`. Without a fallback, an outage
throws `ElsieCacheUnavailableException` instead of hanging. With `UseInMemoryFallback = true`,
operations use a local fallback and log a warning; that fallback is not shared state. Tune
`GetOrCreateWaitTimeout` and `LockTtl` if your factory is slow.

## Next

Continue to [Background jobs](background-jobs.md). Reference page: [caching.md](../caching.md).
