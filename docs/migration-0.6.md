# Migrating to 0.6.0-beta.1

0.6 keeps the 0.5 API and adds a simpler handler model plus more built-ins. Most apps need no
changes. The items below are the ones that can change behavior.

## Handlers: one model

Old module handlers still compile. New code can bind parameters and return plain values:

```csharp
// before
Get("/todos/{id:guid}", ctx =>
{
    var id = ctx.Route<Guid>("id");
    return ElsieResult.Json(store.Get(id));
});

// after
Get("/todos/{id:guid}", (Guid id) => store.Get(id));
```

`ElsieApp.Get/Post/...` and `ElsieRouteGroup.Get/...` map bound delegates too. `Group(prefix)`
returns a fluent `ElsieModuleGroup`. New bindings: `[FromCookie]`, `[FromForm]`, `[AsParameters]`,
`ElsieFormFile`, `ClaimsPrincipal`.

## HTTP semantics

- A method the server does not implement (`TRACE`, `CONNECT`, unknown tokens) now returns **501**
  problem+json, not 404/405. A known method on a wrong path still returns **405** with `Allow`
  (including implicit `HEAD`).
- Oversized request headers now return **431** (was 413). Oversized bodies stay **413**.
- An unsupported `Expect` value on HTTP/1.1 returns **417**; `Expect: 100-continue` still works.
- `Date` is emitted on HTTP/2 and HTTP/3 responses too (HTTP/1.1 already had it).

## Problem details (RFC 9457)

`ElsieResult.Problem` and `ctx.Problem` now always write `type` (default `about:blank`) and a
`title` (defaults to the status reason phrase when omitted). Add extension members with
`extensions:`. `ValidationProblem` includes `type`. If you asserted the exact old JSON, update the
assertions.

## Content negotiation

Typed endpoint results are checked against `Accept`. A request that excludes the produced content
type now gets **406** problem+json with `Vary: Accept` instead of the old representation. Requests
without `Accept` (or with `*/*`) are unchanged. Use `ElsieResults.Negotiate(...)` to offer several
representations.

## Cookies

`Set-Cookie` now enforces RFC 6265bis: cookie names must be valid tokens, `SameSite=None` requires
`Secure`, and the `__Secure-` / `__Host-` prefixes are validated. Invalid combinations throw
`ArgumentException` instead of emitting a cookie browsers reject.

## Output cache

`AddOutputCaching` now registers `IOutputCacheStore` (default `InMemoryOutputCacheStore`). The
middleware accepts a shared store; `WithOutputCache(...)` adds duration/Vary/tags and
`RemoveByTagAsync` invalidates entries. Existing `UseOutputCaching()` calls keep working.
Requests with a `Cookie` or `Authorization` header now bypass the output cache (their responses are
never shared with other clients).

## Removed / not changed

- Nothing was removed in 0.6.
- `ElsieResult.Headers` returns a fresh empty bag when no headers were set (it used to return one
  shared instance). This fixes a concurrency leak; do not rely on reference identity.
