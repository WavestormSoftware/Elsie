# Auth

Two layers:

1. **`ElsieAuth`** (core) — header / API-key / bearer-string gates (no crypto)
2. **`Elsie.Auth`** — cookie session tickets + JWT validation + principal gates + antiforgery + minimal OIDC helpers

## Header / API key (core)

Gates plug into the middleware pipeline (module-scoped or app-wide):

```csharp
Use(ElsieAuth.RequireApiKey("dev-secret", onlyMutatingMethods: true));
Use(ElsieAuth.RequireHeader("X-Tenant", "acme"));
Use(ElsieAuth.RequireBearer(token => token == "ok"));
Use(ElsieAuth.RequireCookie("sid")); // cookie present
```

## Cookie + JWT package

```bash
dotnet add package Elsie.Auth
```

```csharp
ElsieApp.Create(args)
    .Module<App>()
    .Services(s =>
    {
        s.AddElsieAuth(o =>
        {
            o.Cookie = new ElsieCookieAuthOptions
            {
                CookieName = "elsie-auth",
                HttpOnly = true,
                Secure = true,                          // DEFAULT true (strict) — set false for plain-HTTP dev only
                SameSite = ElsieSameSite.Lax,           // Core enum (not ASP.NET)
                SlidingExpiration = true,
                ExpireTimeSpan = TimeSpan.FromHours(8)  // default 8h
                // CookiePrefix = "__Host-"             // enforces Secure + Path=/ + no Domain at startup
            };
            o.Cookie.TicketKeyFromString(Environment.GetEnvironmentVariable("ELSIE_TICKET_KEY")
                ?? "change-me-in-production");

            // Optional JWT — static key or OIDC discovery (JWKS):
            // o.JwtBearer = new ElsieJwtBearerOptions
            // {
            //     Authority = "https://issuer",        // OIDC discovery → JWKS (24h auto-refresh, rollover-safe)
            //     Audience = "api"
            // };
            // …or a static key (no network):
            // o.JwtBearer = new ElsieJwtBearerOptions
            // {
            //     Issuer = "https://issuer",
            //     Audience = "api",
            //     SigningKey = new SymmetricSecurityKey(keyBytes)
            // };
        });
    })
    .Run();
```

Or fluent: `.Auth(o => { ... })` via `ElsieAuthAppExtensions`.

The host attaches a principal before dispatch (`IElsiePrincipalAttacher`): JWT bearer header first when configured, otherwise cookie.

**Cookies.** By default the client-side v1 ticket is used (AES-GCM sealed name/role claims + expiry). When `o.SessionStore` is set, cookies become opaque **v2 session ids** (≥ 128-bit) and the principal lives server-side with sliding TTL renewal on every request (when `Cookie.SlidingExpiration` is true); `SignOutAsync` removes the store entry and clears the cookie. See [sessions.md](sessions.md) for the full session guide.

In-process: `new InMemoryElsieSessionStore()`. Multi-instance: the **`Elsie.Extensions.Auth.Redis`** package provides `RedisSessionStore` (StackExchange.Redis, keys `elsie:session:{id}`, sliding TTL):

```csharp
using Elsie.Extensions.Auth.Redis;
using StackExchange.Redis;

var redis = ConnectionMultiplexer.Connect("localhost:6379");
s.AddElsieAuth(o =>
{
    o.SessionStore = new RedisSessionStore(redis); // or await RedisSessionStore.ConnectAsync("...")
    o.Cookie = new ElsieCookieAuthOptions { TicketKeyFromString(secret) };
});
```

**JWT / JWKS.** With only `Authority` (or `JwksUrl`) configured, signing keys are discovered from the OIDC metadata / JWKS endpoint: `ConfigurationManager`-backed caching, refresh on `JwksRefreshInterval` (default 24 h), previous keys kept during rollover, and an unreachable authority fails validation (→ 401) without ever crashing the request. `AllowHttpMetadata = true` permits plain-HTTP endpoints (dev/tests only); `ValidateIssuerSigningKey` is on by default so unknown `kid` values are rejected.

**Production:** set a long random secret via `TicketKeyFromString` (≥ 16 chars) or a raw 32-byte `TicketKey`. Startup fails in non-Development environments when cookie auth has no key, JWT has no key/authority, antiforgery has no signing key (or cookie ticket key), or data protection has no durable key. Standalone `ElsieApp.Create` defaults to `Production`; set `.EnvironmentName("Development")` or `DOTNET_ENVIRONMENT=Development` locally. Generic Host (`UseElsie`) uses its `IHostEnvironment`.
**Local only:** `AllowInsecureDevelopmentKey = true` installs a well-known key and is rejected at startup outside Development.

## Gates

```csharp
Use(ElsieAuthGates.RequireAuthenticated());
Use(ElsieAuthGates.RequireRole("admin"));
Use(ElsieAuthGates.RequireClaim(ClaimTypes.Name, "ada"));
Use(ElsieAuthGates.RequirePolicy("admin")); // named policy, see below
```

When auth options are configured the gates shape their responses through Challenge/Forbid:

- anonymous → `ctx.Challenge()` → JWT: **401 + `WWW-Authenticate: Bearer`**; cookie with `ChallengeLoginPath`: **302 → login path**; otherwise plain 401
- authenticated but unauthorized → `ctx.Forbid()` → **302 → `ForbidAccessDeniedPath`** (cookie) or plain **403**

## Named policies

```csharp
s.AddElsieAuth(o =>
{
    o.Cookie = …;
    o.AddElsiePolicy("admin", p => p.RequireRole("admin"));
    o.AddElsiePolicy("staff", p => p.RequireRole("staff", "admin").RequireClaim("tenant", "acme"));
});
// module:
Use(ElsieAuthGates.RequirePolicy("admin"));
```

Policies are `IReadOnlyList<Func<ClaimsPrincipal, bool>>` requirements with `RequireRole` / `RequireClaim` / `AddRequirement` shortcuts. An unknown policy name throws at **startup** (module constructors run during app build). For deterministic multi-app setups use `ElsieAuthGates.RequirePolicy(options, name)`.

## Sessions

```csharp
o.SessionStore = new InMemoryElsieSessionStore();   // bounded ~100k, sliding TTL, eviction
// or the Redis package (Elsie.Extensions.Auth.Redis) for multi-instance deployments
```

With a store configured, `SignInAsync` writes the principal to the store and emits a v2 opaque cookie; `SignOutAsync` removes the entry. The default remains the client-side v1 encrypted ticket. See [sessions.md](sessions.md) for Core app sessions (`ctx.Session()`), sliding renewal, removal, concurrent writes and Redis setup.

## Sign-in / sign-out

```csharp
await ctx.SignInCookieAsync("ada", roles: ["user"]);
await ctx.SignInAsync(principal);
await ctx.SignOutAsync();

var user = ctx.GetUser(); // ClaimsPrincipal via ElsiePrincipal
```

## Password hashing

`ElsiePasswordHasher` in `Elsie.Auth` provides PBKDF2-HMAC-SHA256 with a per-password random salt, a versioned format so the work factor can rise later, constant-time verification, rehash detection and a dummy verify for unknown users. No extra NuGet package is required.

```csharp
var hasher = new ElsiePasswordHasher(); // 600,000 iterations, 16-byte salt, 32-byte hash
var stored = hasher.Hash(password);      // Elsie.PBKDF2-SHA256.v1$600000$<salt>$<hash>

if (!hasher.Verify(password, stored, out var needsRehash)) { /* wrong password */ }
if (needsRehash) { stored = hasher.Hash(password); } // store the upgraded hash

// Unknown account: do the same PBKDF2 work to avoid a timing oracle.
hasher.VerifyDummy(password);
```

Options: `new ElsiePasswordHasher(new ElsiePasswordHasherOptions { Iterations = ... })`. Malformed, tampered and unknown-format hashes return `false` without throwing; `NeedsRehash` is true only for well-formed hashes with weaker parameters.

## Signed and encrypted cookies

`ElsieSecureCookie` writes and reads cookie values over `IElsieDataProtector` (from `AddElsieDataProtection`). Values are authenticated, bound to a purpose string and expire; tampered, expired, malformed or swapped cookies return a status instead of throwing.

```csharp
using Elsie.Security;

var cookies = new ElsieSecureCookie(protector); // or DI-resolved IElsieDataProtector
var cookieValue = cookies.Write("user-42", purpose: "session", lifetime: TimeSpan.FromHours(8));
// encrypted by default; pass encrypt: false for an HMAC-signed (readable) value

var result = cookies.Read(ctx.Request.GetCookie("elsie-pref"), purpose: "session");
if (result.Succeeded) { var value = result.Value; }
// result.Status: Missing | Malformed | Tampered | Expired | PurposeMismatch
```

Use a different purpose per feature so a cookie issued for one feature cannot be replayed as another. The helper uses the configured data-protection key ring (`MasterKey` or `KeyFilePath`); production startup rejects an ephemeral key.

## Antiforgery

Double-submit cookie. Mutating requests need header **`X-CSRF-TOKEN`** **or** form field **`__RequestVerificationToken`** (urlencoded/multipart). Tokens are **Base64Url** (safe in forms). Body is buffered once and shared with `BindFormAsync` / `ReadFormAsync`.

```csharp
s.AddElsieAuth(...);
s.AddElsieAntiforgery(); // global CSRF gate by default; cookie is Secure + HttpOnly + SameSite=Strict

// Per-route only (opt out of the global gate):
// s.AddElsieAntiforgery(o => o.ApplyGlobally = false);
// Use(ElsieAntiforgeryService.RequireAntiforgery());

// JSON SPA / API clients:
// GET a route that calls ctx.GetAntiforgeryToken() then send X-CSRF-TOKEN

// HTML forms:
var token = ctx.GetAntiforgeryToken();
// <input type="hidden" name="__RequestVerificationToken" value="…" />
```

See [Dashboard](../samples/Elsie.Sample.Dashboard) (form field) and [Full](../samples/Elsie.Sample.Full) (header + `GET /csrf`).

## OIDC (minimal helpers)

Not a full OIDC middleware stack — helpers only. Prefer **PKCE** + validated id_token:

```csharp
var state = ElsieOidc.CreateState();
var nonce = ElsieOidc.CreateNonce();
var verifier = ElsieOidc.CreateCodeVerifier();
var challenge = ElsieOidc.CreateCodeChallenge(verifier);

var options = new ElsieOidcOptions
{
    Authority = "https://idp.example",
    ClientId = "app",
    RedirectUri = "https://app.example/callback",
    // ClientSecret optional for public clients using PKCE
};

var url = ElsieOidc.BuildAuthorizeUrl(options, state, nonce, codeChallenge: challenge);
// redirect browser to url; on callback verify state, then:
var tokens = await ElsieOidc.ExchangeCodeAsync(http, options, code, codeVerifier: verifier, ct);
var principal = ElsieOidc.PrincipalFromIdToken(
    tokens.IdToken,
    jwtOptions,                 // must set SigningKey for signature validation
    expectedNonce: nonce);
// Unvalidated payload parse is opt-in only:
// ElsieOidc.PrincipalFromIdToken(idToken, jwt: null, allowUnvalidated: true); // DEV ONLY
```

## See also

- [pipelines-and-errors.md](pipelines-and-errors.md)
- [security.md](security.md)
- [hosting-and-aot.md](hosting-and-aot.md)

> Note: the Redis-backed session store (`Elsie.Extensions.Auth.Redis`) plugs into the same `IElsieSessionStore` seam for multi-instance deployments; see [sessions.md](sessions.md).
