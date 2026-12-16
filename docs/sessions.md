# Sessions

Elsie has two server-side session facilities with the same storage pattern:

1. **App sessions** (`Elsie.Core`, `ElsieSession`): `ctx.Session()` with typed values, flash
   messages, id regeneration and abandon, stored through `IElsieSessionDataStore`.
2. **Auth sessions** (`Elsie.Auth`): cookie-auth principal storage through `IElsieSessionStore`.
   When configured, cookies carry an opaque v2 session id instead of a client-side ticket.

Both ship with a bounded in-memory store for one server. For several servers,
**`Elsie.Extensions.Auth.Redis`** supplies `RedisSessionStore` for auth sessions, and
**`Elsie.Extensions.Redis`** supplies `RedisElsieSessionDataStore` for app sessions.

## App sessions (`ctx.Session()`)

```csharp
using Elsie;

services.AddElsieSession(o =>
{
    o.CookieName = "elsie.session";      // default
    o.IdleTimeout = TimeSpan.FromMinutes(20);
    o.SlidingExpiration = true;          // default
    // Secure = true by default; set false only for plain-HTTP local development.
});

Get("/cart", (ElsieContext ctx) =>
{
    var session = ctx.Session();
    var cart = session.Get<List<string>>("cart") ?? [];
    session.Set("cart", cart);
    session.SetFlash("notice", "Saved.");
    return ElsieResult.Json(cart);
});
```

- Values and flash entries are JSON-serialized (`System.Text.Json`).
- `GetFlash<T>` reads once and removes; `PeekFlash<T>` reads without consuming.
- `RegenerateId()` rotates the id (call after sign-in to prevent fixation).
- `Abandon()` removes the store entry and expires the cookie.
- The default in-memory store (`InMemoryElsieSessionDataStore`) is bounded by
  `ElsieSessionOptions.MaxEntries` (default 100,000) with idle expiry and eviction of the oldest
  entries. For several servers, register `RedisElsieSessionDataStore` (see below).
- `ElsieSessionMiddleware` loads the session before the pipeline and saves it after:
  - `SlidingExpiration = true` re-saves the session with a fresh `IdleTimeout` on each request;
  - `SlidingExpiration = false` only saves dirty/new sessions, so an idle session expires.
- A cookie is written only when the session is new or changed.

## Auth sessions (`IElsieSessionStore`)

```csharp
using Elsie.Auth;

services.AddElsieAuth(o =>
{
    o.Cookie = new ElsieCookieAuthOptions
    {
        CookieName = "elsie-auth",
        Secure = true,
        SameSite = ElsieSameSite.Lax,
        SlidingExpiration = true
    };
    o.Cookie.TicketKeyFromString(secret); // required outside Development
    o.SessionStore = new InMemoryElsieSessionStore(); // single server
});
```

- `SignInAsync` / `SignInCookieAsync` writes the serialized principal to the store and emits an
  opaque v2 cookie (`v2.` prefix, ≥128-bit id). Without `SessionStore`, Elsie keeps the
  client-side encrypted v1 ticket.
- On each authenticated request the principal attacher reads the store with
  `GetAsync(sessionId)`. When `Cookie.SlidingExpiration` is true it re-stores the same payload
  with a fresh `Cookie.ExpireTimeSpan`; when false, the TTL is not renewed.
- `SignOutAsync` calls `RemoveAsync(sessionId)` and clears the cookie. A tampered or unknown id is
  ignored and the request stays anonymous.
- `InMemoryElsieSessionStore` is bounded (default ~100,000 entries), has sliding TTL and evicts
  the least-recently-used entries. It is single-node only.
- Concurrent requests for the same session may write concurrently; last write wins per session id.
  Session payloads are self-contained, and ids are opaque random values. Do not rely on
  read-modify-write ordering across simultaneous requests; use a dedicated store/row lock if a
  workflow requires strict ordering.

## Redis session store (`RedisSessionStore`)

Package **`Elsie.Extensions.Auth.Redis`** stores sessions in Redis under
`elsie:session:{id}` (prefix configurable) with a TTL.

```csharp
using Elsie.Extensions.Auth.Redis;
using StackExchange.Redis;

var redis = await ConnectionMultiplexer.ConnectAsync(configuration["Redis:Configuration"]!);

services.AddElsieAuth(o =>
{
    o.Cookie = new ElsieCookieAuthOptions { /* TicketKeyFromString(secret) in production */ };
    o.SessionStore = new RedisSessionStore(redis, new RedisSessionStoreOptions
    {
        KeyPrefix = "elsie:session:",
        OperationTimeoutMilliseconds = 100
    });
});
```

`RedisSessionStore` supports:

- **Sliding expiry**: `SetAsync` writes the payload with the supplied TTL; the auth attacher
  re-stores with a fresh `ExpireTimeSpan` on each authenticated request when
  `SlidingExpiration` is true.
- **Renewal and removal**: explicit renewal is a normal `SetAsync`; `SignOutAsync` removes the
  key. TTL expiry is handled by Redis.
- **Timeout**: every operation is bounded by `OperationTimeoutMilliseconds` (default 100 ms) and
  throws a `TimeoutException` with the configured limit if Redis does not answer; it never waits
  indefinitely.
- **Concurrent writes**: writes use `SET` (`When.Always`) per session id; concurrent requests can
  race, with one payload as the final value. Reads and writes are atomic per Redis command.
- **Custom prefix**: `KeyPrefix` is normalized to end with `:`.
- Use `new RedisSessionStore(existingMultiplexer)` to share the connection; use
  `RedisSessionStore.ConnectAsync(connectionString)` only when the store should own a dedicated
  connection.

The Redis store accepts an existing `IConnectionMultiplexer`; share one multiplexer across the
session store, app cache and output cache as shown in [caching.md](caching.md) and
[production.md](production.md).

## Redis app-session store (`ctx.Session()`)

Package **`Elsie.Extensions.Redis`** also provides `RedisElsieSessionDataStore` for Core app
sessions (`IElsieSessionDataStore`). It serializes `ElsieSessionData` as JSON under
`{KeyPrefix}app-session:{id}` (default `elsie:app-session:{id}`) with the session idle timeout as
the Redis TTL.

```csharp
using Elsie;
using Elsie.Extensions.Redis;
using StackExchange.Redis;

var redis = await ConnectionMultiplexer.ConnectAsync(configuration["Redis:Configuration"]!);

ElsieApp.Create(args)
    .Services(s =>
    {
        // Registers RedisElsieSessionDataStore (plus cache/output cache).
        s.AddElsieRedis(redis, o => o.KeyPrefix = "myapp:");
        // AddElsieSession keeps the registered Redis IElsieSessionDataStore (TryAddSingleton).
        s.AddElsieSession(o =>
        {
            o.CookieName = "elsie.session";
            o.Secure = true;
        });
    });
```

- Register only the app-session store with `s.AddElsieRedisSessionDataStore(redis, ...)` if you
do not need Redis cache/output cache.
- `SetAsync` writes the serialized session with the supplied idle timeout; the session middleware
re-stores on each request when `SlidingExpiration` is true and removes the entry on `Abandon()`.
- `GetAsync` returns `null` when the key is missing, expired or contains invalid JSON.
- Operations use the shared `RedisElsieOptions.OperationTimeoutMilliseconds` timeout. On timeout or
Redis outage they throw `ElsieCacheUnavailableException` with a "Redis session operation"
message; app sessions fail fast instead of continuing with server-local state.
- Auth sessions (`RedisSessionStore` from `Elsie.Extensions.Auth.Redis`, default prefix
`elsie:session:`) and app sessions (`RedisElsieSessionDataStore`, default prefix
`elsie:app-session:`) use separate key prefixes, so both can share one Redis database.

## One-place multi-server setup

```csharp
using Elsie;
using Elsie.Auth;
using Elsie.Extensions.Auth.Redis;
using Elsie.Extensions.Redis;
using Elsie.Web;
using StackExchange.Redis;

var redis = await ConnectionMultiplexer.ConnectAsync(configuration["Redis:Configuration"]!);

ElsieApp.Create(args)
    .Services(s =>
    {
        s.AddElsieRedis(redis, o => o.KeyPrefix = "myapp:"); // cache + output cache + app-session store
        s.AddOutputCaching();
        s.AddElsieSession(o =>
        {
            o.CookieName = "elsie.session";
            o.Secure = true;
        });
        s.AddElsieAuth(o =>
        {
            o.Cookie = new ElsieCookieAuthOptions { /* secure TicketKey */ };
            o.SessionStore = new RedisSessionStore(redis);
        });
    })
    .UseOutputCaching();
```

With `AddElsieRedis` and `AddElsieSession`, both `ctx.Session()` (prefix `{KeyPrefix}app-session:`)
and auth sessions (`RedisSessionStore`, prefix `elsie:session:`) work across servers on the same
connection. The in-memory defaults remain for single-node apps.

## See also

- [auth.md](auth.md)
- [caching.md](caching.md)
- [security.md](security.md)
- [production.md](production.md)
