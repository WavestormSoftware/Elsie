# Caching and output caching

Elsie has two cache layers:

- **Application cache** (`IElsieCache`): typed key/value cache for handlers and services, with
  TTL, tag invalidation and stampede-safe get-or-create.
- **Output cache** (`OutputCachingMiddleware` / `IOutputCacheStore`): caches complete HTTP
  responses for `GET`/`HEAD` routes.

Both have an in-memory default and an optional Redis backend for multi-server deployments.

## Application cache (in-memory)

```bash
dotnet add package Elsie
```

```csharp
using Elsie.Caching;
using Elsie.Web;

var app = ElsieApp.Create(args)
    .Cache(o =>
    {
        o.MaxEntries = 10_000;
        o.MaxBytes = 64L * 1024 * 1024;
        o.DefaultTtl = TimeSpan.FromMinutes(5);
        o.CleanupInterval = TimeSpan.FromMinutes(1);
    });

app.Get("/product/{id:int}", async (int id, ElsieContext ctx) =>
{
    var cache = ctx.Cache(); // or inject IElsieCache into a module/service
    var product = await cache.GetOrCreateAsync(
        $"product:{id}",
        async ct => await LoadProductAsync(id, ct),
        TimeSpan.FromMinutes(10),
        tags: ["products", $"product:{id}"]);
    return ElsieResult.Json(product);
});

app.Delete("/admin/products/refresh", async (ElsieContext ctx) =>
{
    await ctx.Cache().RemoveByTagAsync("products");
    return ElsieResult.NoContent();
});
```

API:

```csharp
T? value = await cache.GetAsync<T>(key);
await cache.SetAsync(key, value, ttl: TimeSpan.FromMinutes(5), tags: ["items"]);
T? value = await cache.GetOrCreateAsync(key, ct => LoadAsync(ct), ttl, tags);
await cache.RemoveAsync(key);
await cache.RemoveByTagAsync("items");
```

Behavior of `InMemoryElsieCache`:

- Values are serialized with `System.Text.Json` (`ElsieJson.DefaultOptions`), so reads return a
  fresh object graph and the same API works with Redis.
- `ttl` defaults to `ElsieCacheOptions.DefaultTtl` (5 minutes). A missing or non-positive TTL
  uses the default; explicit non-positive TTL throws `ArgumentOutOfRangeException`.
- Size limits: LRU eviction at `MaxEntries` (default 10,000) and `MaxBytes` (default 64 MiB
  serialized bytes). An entry larger than `MaxBytes` is not stored.
- Cleanup sweep: a timer removes expired entries every `CleanupInterval` (default 1 minute);
  expired keys are also removed on access.
- Stampede protection: concurrent `GetOrCreateAsync` calls for one key run the factory once.
  Other callers wait for that result and reuse it. If the factory throws, the lock is released
  and the next caller can retry.
- Tag invalidation is case-insensitive and removes only entries carrying that tag.
- Memory-only: each server has its own cache; use Redis for shared state.

## Redis backing (multi-server)

```bash
dotnet add package Elsie.Extensions.Redis
```

Create one `ConnectionMultiplexer` and share it with the session store, app cache and output
cache:

```csharp
using Elsie;
using Elsie.Auth;
using Elsie.Caching;
using Elsie.Extensions.Auth.Redis;
using Elsie.Extensions.Redis;
using Elsie.Web;
using Microsoft.Extensions.DependencyInjection;
using StackExchange.Redis;

var redis = await ConnectionMultiplexer.ConnectAsync(configuration["Redis:Configuration"]!);

ElsieApp.Create(args)
    .Services(s =>
    {
        // Registers IElsieCache, IOutputCacheStore and the app-session store (RedisElsieSessionDataStore).
        s.AddElsieRedis(redis, o =>
        {
            o.KeyPrefix = "myapp:";                    // keys: myapp:cache:, myapp:out:, myapp:tag:, myapp:lock:, myapp:app-session:
            o.OperationTimeoutMilliseconds = 150;      // bounded Redis calls, never hang
            o.UseInMemoryFallback = true;              // optional fail-soft local fallback
        });

        // Output cache middleware uses the registered RedisOutputCacheStore.
        s.AddOutputCaching();

        // ctx.Session() app sessions use the same multiplexer (RedisElsieSessionDataStore).
        s.AddElsieSession();

        // Auth server-side sessions use the same multiplexer.
        s.AddElsieAuth(o =>
        {
            o.Cookie = new ElsieCookieAuthOptions { /* TicketKeyFromString(secret) in production */ };
            o.SessionStore = new RedisSessionStore(redis);
        });
    })
    .UseOutputCaching();
```

`AddElsieRedis` is a convenience for registering both stores. Use `AddElsieRedisCache(...)` or
`AddElsieRedisOutputCache(...)` when you need only one, or construct `RedisElsieCache` /
`RedisOutputCacheStore` directly with the same multiplexer.

### Redis app cache behavior

- `SetAsync` stores the JSON payload with Redis `PX` expiry and adds the key to each tag set.
- `RemoveByTagAsync` deletes every key in the tag set and the tag index.
- `GetOrCreateAsync` uses a short distributed Redis lock (`SET NX PX`, then a second cache check)
  so concurrent requests on different servers run the factory once. Waiters poll until the value
  appears or `GetOrCreateWaitTimeout` (default 10 seconds) expires; the lock has its own
  `LockTtl` (default 30 seconds) and is released with compare-and-delete. If the lock holder
  fails, the finally block releases the lock and the factory exception reaches that caller.
- Every Redis call is bounded by `OperationTimeoutMilliseconds` (default 100 ms). On connection
  failure or timeout:
  - With a fallback configured (`UseInMemoryFallback = true`, or explicit `CacheFallback` /
    `OutputCacheFallback`), operations use that fallback and log a warning; successful writes and
    invalidations also mirror to the fallback.
  - Without a fallback, operations throw `ElsieCacheUnavailableException` with a clear message;
    they do not hang.
- Default in-memory fallback is bounded like `InMemoryElsieCache`; fallback state is local to
  each server and is only a resilience aid, not shared state.
- Redis keys always include `KeyPrefix`; tags are lower-cased for Redis key stability.

## Output caching

`ElsieApp.UseOutputCaching()` / `AddOutputCaching()` caches successful buffered `GET`/`HEAD`
responses keyed by method + path + query + `Accept-Encoding` plus endpoint `VaryByQuery` /
`VaryByHeader` variations. It honors `Cache-Control: no-store`/`no-cache`, bypasses requests with
`Cookie` or `Authorization`, never caches responses that set cookies, and composes with `ETag` /
`If-None-Match` for `304` responses.

```csharp
Get("/todos", () => todos)
    .WithOutputCache(p =>
    {
        p.Duration = TimeSpan.FromSeconds(30);
        p.VaryByQuery("page").VaryByHeader("Accept-Language").Tag("todos");
    });

await outputCacheStore.RemoveByTagAsync("todos");
```

In-memory output cache uses bounded LRU (`MaxEntries` default 1024, `MaxCacheBytes` default
64 MiB). For multi-server pages, register `RedisOutputCacheStore` (or `AddElsieRedis`): entries
are stored with the endpoint's `Duration` as Redis TTL, and tag invalidation removes cached pages
on every server. `IOutputCacheStore.SetWithTtlAsync(key, entry, ttl, ct)` is the TTL-aware write
used by the middleware; custom stores can implement it without breaking the older `SetAsync`
contract.

## Memory vs Redis

| Concern | In-memory default | Redis extension |
|---------|-------------------|-----------------|
| Scope | One server | All servers sharing the multiplexer |
| App cache | `InMemoryElsieCache` | `RedisElsieCache` |
| Output cache | `InMemoryOutputCacheStore` | `RedisOutputCacheStore` |
| TTL | Local timer + access checks | Redis `PX` expiry |
| Tags | Local tag index | Redis tag sets |
| Stampede | Per-key async lock | Redis lock + re-check |
| Outage | n/a | Timeout + clear error or local fallback |
| Key prefix | n/a | `RedisElsieOptions.KeyPrefix` (default `elsie:`) |
| Limits | `MaxEntries` / `MaxBytes` | Redis memory policy; fallback uses memory limits |

## Production checklist

- Use Redis when more than one server serves the same cacheable state.
- Share one `IConnectionMultiplexer` for sessions, app cache, output cache (and rate limiting if
  used) instead of opening one connection per feature.
- Set `KeyPrefix` per app/environment to avoid collisions in a shared Redis database.
- Keep `OperationTimeoutMilliseconds` short; enable `UseInMemoryFallback` only if serving slightly
  stale/local data during a Redis outage is acceptable.
- Tune `GetOrCreateWaitTimeout` and `LockTtl` around your slowest factory; ensure the lock TTL is
  longer than the factory work or renewal/duplicate work can happen.
- Never cache secrets or per-user responses in shared output cache; the middleware already
  bypasses credentialed requests and cookie-setting responses.

## See also

- [sessions.md](sessions.md)
- [production.md](production.md)
- [middleware.md](middleware.md)
- [rate-limiting.md](rate-limiting.md)
