# Production hardening

This guide covers the request-lifecycle and connection-level knobs introduced in 0.4.1-beta.1:
per-request deadlines, connection governance, output caching, compression, and decompression.
It pairs with [production-checklist.md](production-checklist.md) and [middleware.md](middleware.md).

## Development diagnostics and startup output

Production never renders the Development diagnostics page: unhandled exceptions stay the generic
500 RFC 9457 Problem Details response without exception type, message or stack trace, even if
`ShowExceptionDetails` is set. The rich page, request headers (sensitive values redacted) and
cached source snippets are Development-only; see [development.md](development.md).

Startup prints a compact block (app banner, environment, listening URLs, route summary, Ready
line). If any listener is plain HTTP while the environment is Production, the block prints a clear
`Warning: serving plain HTTP in Production...` line; with no routes registered it prints a
`Warning: no routes are registered.` line. Keep the block quiet with
`.Server(o => o.Startup.Enabled = false)` or respect `Logging:LogLevel` (`Warning`/`None`); request
completion logs remain one aligned line per request (errors do not print twice).

> Protocol strictness note: HTTP/1.1 requests must carry exactly one non-empty `Host` header
> (RFC 7230 §5.4); HTTP/2 requests must carry `:authority` except CONNECT / `OPTIONS *` —
> deliberately stricter than RFC 9113 §8.3.1, which also allows a bare `Host` header as a
> fallback. Clients sending HTTP/2 with only `Host` (no `:authority`) are rejected.

## Prometheus metrics

```csharp
app.Metrics("/metrics");
```

Serves the built-in `Elsie` meter as Prometheus text (version 0.0.4): request counts by status,
request duration count/sum, active requests/connections, request/response body bytes and WebSocket
connections.

`/metrics` is **not open by default in Production**: it returns **404** unless a guard is
configured. Development remains open for local scraping.

```csharp
// Bearer token (401 + WWW-Authenticate: Bearer on missing/wrong token)
app.Metrics("/metrics", o => o.BearerToken = config["Metrics:Token"]!);

// Allow-list predicate (404 when it returns false)
app.Metrics("/metrics", o => o.AllowPredicate = ctx =>
    string.Equals(ctx.Request.GetHeader("X-Internal"), "yes", StringComparison.Ordinal));

// Explicit opt-in (use only on a private listener/network)
app.Metrics("/metrics", o => o.AllowAnonymous = true);
```

Bearer tokens are compared in constant time; `o.HeaderName` changes the inspected header
(default `Authorization`). The host has no separate internal-port listener, so restrict by
predicate (`RemoteIp` / internal header) and listen only on a loopback or private interface when
possible. See [observability.md](observability.md#prometheus-metrics-guard).

## Request deadline

`ElsieApp.UseRequestDeadline(TimeSpan)` (or `Services(s => s.AddRequestDeadline(...))`) aborts a
handler that exceeds the span with **408 Request Timeout** when the response has not been started.
The deadline is linked into the handler's dispatch cancellation token, so the handler observes
`RequestAborted` cancellation. WebSocket upgrades and streaming (`BodyWriter` / SSE) responses are
exempt because their handler returns a terminal result immediately.

```csharp
.UseRequestDeadline(TimeSpan.FromSeconds(10))
```

| Concern | Behavior |
|---------|----------|
| Slow handler | Cancelled; 408 when the response hasn't started |
| Fast handler | Unaffected |
| WebSocket / SSE | Exempt — the deadline does not cancel the streaming phase |
| Zero / negative deadline | Disables enforcement (pass-through) |

## Connection governance

`ElsieServerOptions` (via `.Server(o => ...)`) controls connection acceptance and keep-alive:

| Option | Default | Meaning |
|--------|---------|---------|
| `MaxConcurrentConnections` | 10 000 | Total concurrent accepted connections (TCP + HTTP/3). Over the limit, new TCP connections get a graceful **503**; HTTP/3 connections are **refused** (no response possible on QUIC pre-handshake). |
| `MaxConnectionsPerIp` | 0 (off) | Per-source-IP concurrent-connection cap. Opt-in; NATs / shared egress IPs can cause false positives, so set conservatively. Over the cap → 503 (TCP) / refused (h3). |
| `KeepAliveMaxRequests` | 1000 | Max requests per HTTP/1.1 keep-alive connection before the server sends `Connection: close` and closes it. `0` disables the cap. |

```csharp
.Server(o =>
{
    o.MaxConcurrentConnections = 5000;
    o.MaxConnectionsPerIp = 50;      // opt-in
    o.KeepAliveMaxRequests = 2000;
})
```

## Output caching

`ElsieApp.UseOutputCaching()` (or `Services(s => s.AddOutputCaching(...))`) caches successful
GET/HEAD responses in an in-memory LRU (default **1024 entries / 64 MiB**) keyed by
method + route + query + `Accept-Encoding` (the cache stores the uncompressed result; compression is
re-negotiated per request after a cache hit).
It honors `Cache-Control: no-store` / `no-cache` on the request and response, and composes with
`WithETag` so a cached response is served as **304** when `If-None-Match` matches the stored ETag.

```csharp
.UseOutputCaching()
// or
.Services(s => s.AddOutputCaching(o => { o.MaxEntries = 1024; o.MaxCacheBytes = 64L * 1024 * 1024; }))
```

Only buffered (non-streaming) 200 responses are cached. `Cache-Control: no-store`/`no-cache` on the
request or response opts out, and responses that carry `Set-Cookie` are never cached (a shared cache
would replay one client's cookie to another). The default store is in-memory and per-process; for
horizontal scaling register the Redis-backed store (`Elsie.Extensions.Redis` →
`RedisOutputCacheStore`), which stores entries with the endpoint's duration as Redis TTL and
supports tag invalidation across servers. See [caching.md](caching.md).

## Multi-server setup (Redis)

Use one `IConnectionMultiplexer` for auth sessions, the general app cache and the distributed
output-cache store. Package references: `Elsie.Extensions.Redis` and
`Elsie.Extensions.Auth.Redis`.

```csharp
using Elsie;
using Elsie.Auth;
using Elsie.Caching;
using Elsie.Extensions.Auth.Redis;
using Elsie.Extensions.Redis;
using Elsie.Web;
using StackExchange.Redis;

var redis = await ConnectionMultiplexer.ConnectAsync(configuration["Redis:Configuration"]!);

ElsieApp.Create(args)
    .Services(s =>
    {
        // IElsieCache + IOutputCacheStore + app-session store over the shared connection
        s.AddElsieRedis(redis, o =>
        {
            o.KeyPrefix = "myapp:";
            o.OperationTimeoutMilliseconds = 150;
            o.UseInMemoryFallback = true; // optional fail-soft local fallback
        });
        s.AddOutputCaching();
        s.AddElsieSession(o =>
        {
            o.CookieName = "elsie.session";
            o.Secure = true;
        });
        s.AddElsieAuth(o =>
        {
            o.Cookie = new ElsieCookieAuthOptions { /* TicketKeyFromString(secret) */ };
            o.SessionStore = new RedisSessionStore(redis);
        });
    })
    .UseOutputCaching();
```

- **Sessions**: auth sessions become opaque v2 cookies with sliding TTL stored in Redis; sign-out
  removes the entry. `ctx.Session()` app sessions use `RedisElsieSessionDataStore` under
  `{KeyPrefix}app-session:`. See [sessions.md](sessions.md).
- **App cache**: inject `IElsieCache` or call `ctx.Cache()`; supports TTL, tag invalidation and
  stampede-safe get-or-create across servers. See [caching.md](caching.md).
- **Output cache**: `RedisOutputCacheStore` is used by the output-cache middleware; tag invalidation
  clears pages on every server.
- **Redis outage**: operations are capped at `OperationTimeoutMilliseconds` and fail with
  `ElsieCacheUnavailableException` (or use the configured fallback store) instead of hanging.
- **Rate limiting**: pass the same multiplexer to `Elsie.Extensions.RateLimiting.Redis` if you use
distributed limits; see [rate-limiting.md](rate-limiting.md).

For single-server deployments, the in-memory defaults remain: `AddElsieCache()`, `UseOutputCaching()`,
`InMemoryElsieSessionStore` / `InMemoryElsieSessionDataStore`.

## Response compression

`ElsieApp.Compression()` enables gzip/brotli response compression (`.Server(o => o.EnableResponseCompression = true)`).
Compression is applied by the host after the Core pipeline, so it composes with output caching —
each `Accept-Encoding` variant is cached as a separate entry. SSE is left uncompressed to preserve
per-event delivery semantics.

## Request decompression

`ElsieApp.UseRequestDecompression()` decodes `gzip`/`deflate`/`br` request bodies (stacked codings
decoded in reverse application order). Unsupported codings → 415; a decoded body above
`ElsieRequestDecompressionOptions.MaxDecompressedBodySize` (default 10 MiB) → 413 mid-stream.

**`ContentLength` after decompression:** decoding is streaming (never buffered), so
`ElsieRequest.ContentLength` keeps reporting the **wire (compressed) size** the client sent. It is
**not** rewritten to the decoded length. Read the decoded stream rather than trusting `ContentLength`
for the decoded byte count.

## See also

- [middleware.md](middleware.md)
- [production-checklist.md](production-checklist.md)
- [http3.md](http3.md)