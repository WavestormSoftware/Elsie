# Security notes

Elsie is a small HTTP stack. Treat production like any other custom host.

## Defaults that matter

| Setting | Default | Production guidance |
|---------|---------|---------------------|
| Cookie `TicketKey` | Required (or dev flag) | Long random secret; never commit |
| `AllowInsecureDevelopmentKey` | off unless you set it | **Never** in prod |
| General cookie `Secure` / `HttpOnly` / `SameSite` | **true** / **true** / `Lax` | Set `Secure = false` only for plain-HTTP local dev; `__Host-` prefix forbids it anyway |
| Cookie auth `Secure` / `HttpOnly` / `SameSite` | **true** / **true** / `Lax` | Set false only for plain-HTTP local dev |
| Session cookie `Secure` / `HttpOnly` / `SameSite` | **true** / **true** / `Lax` | Set `Secure = false` only for plain-HTTP local dev |
| Antiforgery `Secure` / `HttpOnly` / `SameSite` | **true** / **true** / `Strict` | Global gate on by default (`ApplyGlobally`); tokens are returned by `GetAntiforgeryToken()` |
| HSTS helper | opt-in `AddElsieHsts()` / `.Hsts()` | One year + `includeSubDomains`, HTTPS only; add `preload` only when ready |
| Password hashing | PBKDF2-HMAC-SHA256, 600,000 iterations | Use `ElsiePasswordHasher`; rehash when `NeedsRehash` |
| Data protection key | required outside Development | `MasterKey` or `KeyFilePath`; startup fails if ephemeral in production |
| Cookie auth / JWT / antiforgery keys | required outside Development | Startup fails when missing; `AllowInsecureDevelopmentKey` is Development only |
| Cookie `MaxAge` | 8 h | Emitted in `Set-Cookie`; `ExpireTimeSpan` drives the actual ticket/session lifetime |
| Cookie `CookiePrefix` | unset | `__Host-` validated at startup (Secure + Path=/ + no Domain); name must start with the prefix |
| Server-side sessions | **off** (client-side v1 ticket) | Opt into `SessionStore` for logout/revocation; opaque ≥128-bit v2 ids |
| Cookie / antiforgery `SameSite` | `ElsieSameSite.Lax` / `Strict` | Use `None` + `Secure` only for cross-site HTTPS |
| `UseForwardedHeaders` | **false** | Enable only behind a trusted proxy |
| Rate-limit partition | **RemoteIp only** | Use `ForwardedPartitionKey` only with trusted XFF |
| `MaxRequestBodyBytes` | 10 MiB | Lower for APIs that don’t need big posts |
| `RequestBodyIdleTimeout` | 30s | Slow-loris guard on body reads |
| `DisableContinue` | false | Leave false so `Expect: 100-continue` works |
| `AbortRequestsOnClientDisconnect` | true | Cancels `RequestAborted` on peer close |
| `ShutdownAbortConnections` | true | Force-close sockets after drain timeout |
| `/metrics` endpoint | open in Development; **404 in Production** unless guarded | Use `BearerToken` or `AllowPredicate`; never `AllowAnonymous` on a public listener |
| Request logging | route template + status/duration/bytes; no query/headers/bodies | Keep `IncludeQueryString`/`IncludeHeaders` off unless needed; sensitive headers stay redacted |
| Request ids | `X-Request-Id`/`X-Correlation-Id` accepted if safe; always echoed | Set `RequestId.HeaderName` / `AcceptIncomingHeader` to match your ingress |
| Static files | path-safe | Keep roots outside secrets |

## HTTP/1.1 framing

- Rejects **Content-Length + Transfer-Encoding** together (smuggling).
- Rejects **differing duplicate Content-Length** values; equal duplicates accepted.
- `Transfer-Encoding` must be **chunked only** (no coding lists).
- Chunk-size / request lines capped (`MaxRequestLineLength`, default 8 KiB).
- Request paths canonicalized at the host boundary (`//`, `.`/`..`); root-escaping `..`, `\\`, and NUL → **400**.
- Every response carries an RFC 9110 `Date` header on HTTP/1.1, HTTP/2 and HTTP/3 unless the app set one.
- Unsupported `Expect` values → **417**; `Expect: 100-continue` keeps working.
- Oversized request headers → **431**; oversized bodies → **413**.
- `TRACE` / `CONNECT` and unknown methods → **501** without echoing the request.
- Compression honors `Accept-Encoding` q-values and sets `Vary: Accept-Encoding`.
- Request bodies stream; idle timeout on body reads → **408** (`ElsieRequestException`).

## Cookies (RFC 6265bis)

`Set-Cookie` names must be valid tokens; invalid names throw instead of being silently escaped.
`SameSite=None` requires `Secure`, and the `__Secure-` / `__Host-` prefixes are enforced
(`__Host-` also requires `Path=/` and no `Domain`). Request parsing unquotes DQUOTE-wrapped
cookie values and keeps the first value for duplicate names.

## Server-side sessions and flash

```csharp
.Services(s => s.AddElsieSession(o =>
{
    o.CookieName = "sid";
    o.IdleTimeout = TimeSpan.FromMinutes(30);
    // Secure = true by default; set false only for plain-HTTP local dev.
}));

Get("/set", (ElsieContext ctx) =>
{
    var session = ctx.Session();
    session.Set("user", "ada");
    session.SetFlash("notice", "Saved.");
    return "ok";
});

Get("/read", (ElsieContext ctx) =>
{
    var session = ctx.Session();
    return $"{session.Get<string>("user")} / {session.GetFlash<string>("notice")}";
});
```

Sessions are server-side (opaque 256-bit id cookie, HttpOnly, SameSite=Lax, browser-session
lifetime), with a bounded in-memory store by default (`IElsieSessionDataStore` is the seam for
Redis or another shared store). `RegenerateId()` rotates the id after sign-in; `Abandon()` removes
the store entry and expires the cookie. Flash values are read once (`GetFlash`) or peeked
(`PeekFlash`).

## CSP nonce

Put `{nonce}` in the CSP and read the per-request value with `ElsieCspNonce.Get(ctx)`:

```csharp
.Services(s => s.AddElsieSecurityHeaders(o =>
    o.ContentSecurityPolicy = "script-src 'nonce-{nonce}'; object-src 'none'"));

Get("/page", ctx => ElsieResult.Html($"<script nonce=\"{ElsieCspNonce.Get(ctx)}\">…</script>"));
```

Each response gets a fresh nonce; the placeholder is replaced in the header. `Permissions-Policy`
stays configurable (`ElsiePermissionsPolicy.None("camera", "microphone")` builds the value).

## Cookie sessions

- Tickets are **AES-GCM** sealed claims + expiry.
- `TicketKeyFromString` requires ≥ **16** characters (SHA-256 → 32-byte key).
- Set `Secure = true` and `SameSite = ElsieSameSite.Lax|Strict|None` for HTTPS.

## Headers / keys

- `ElsieAuth.RequireApiKey` / `RequireHeader` use constant-time compare.
- Prefer TLS (proxy or Elsie HTTPS) for anything sensitive.
- Baseline browser headers: `ElsieSecurityHeaders.DefaultAfter()` (after-style middleware transform).

## Reverse proxy

```csharp
.Server(o =>
{
    o.UseForwardedHeaders = true; // only if proxy strips untrusted X-Forwarded-*
    o.MaxRequestBodyBytes = 1_000_000;
    o.MaxConcurrentConnections = 10_000;
    o.RequestHeadersTimeout = TimeSpan.FromSeconds(30);
    o.RequestBodyIdleTimeout = TimeSpan.FromSeconds(30);
})
```

Recommended: terminate TLS on the proxy; Elsie listens on loopback HTTP/1.1.

## Antiforgery

Browser cookie apps should register `AddElsieAntiforgery` and `Use(ElsieAntiforgeryService.RequireAntiforgery())` on mutating routes. Double-submit cookie + `X-CSRF-TOKEN` header **or** form field `__RequestVerificationToken` (Base64Url tokens; see Dashboard sample).

## What we test

Automated tests cover (Web + Auth suites):

- Body over limit → **413**; oversized headers → client error
- Static path traversal / encoded `..` does not leak files
- Forwarded headers on/off + CRLF host rejection
- Cookie ticket tamper / wrong key / expired / garbage
- Short ticket secrets rejected; missing key without dev flag fails DI setup
- API-key gate rejects wrong keys
- HTTP/1.1 parser body/header limits + adversarial framing (CL+TE, dup CL, TE list, giant chunk line)
- `Expect: 100-continue`, path canonicalization, body idle → 408, shutdown abort
- 405 / 404 problem bodies do not leak handler data
- Antiforgery header + form field paths
- Static path directory-boundary (sibling root-prefix)
- Response header / cookie attribute / download-name CR/LF rejection
- Unsafe `X-Request-Id` values are not echoed

## CI / supply chain

Repo CI runs `dotnet list package --vulnerable` and packs all package IDs. Dependabot watches NuGet + GitHub Actions weekly (`.github/dependabot.yml`).

## Out of scope (for now)

- Full HTTP/2 adversarial fuzzing beyond the h2spec hard gate
- Full OIDC middleware (helpers + PKCE only; `PrincipalFromIdToken` requires JWT validation unless `allowUnvalidated: true`)
- WAF / rate limit at the edge (use proxy + Elsie rate-limit middleware)

## Password hashing

`ElsiePasswordHasher` (`Elsie.Auth`) uses PBKDF2-HMAC-SHA256 with a fresh 16-byte salt per password, 600,000 iterations by default, and a versioned Base64Url format (`Elsie.PBKDF2-SHA256.v1$iterations$salt$hash`). Verification compares in constant time (`CryptographicOperations.FixedTimeEquals`); malformed, tampered or unknown-format hashes return `false` without throwing and still run the dummy PBKDF2 work. Call `VerifyDummy(password)` when a user does not exist so login timing does not reveal account existence. `Verify(..., out var needsRehash)` and `NeedsRehash` tell you when to upgrade a stored hash after raising iterations. No additional NuGet dependency is needed.

## Signed and encrypted cookies

`ElsieSecureCookie` (`Elsie.Core`, namespace `Elsie.Security`) wraps `IElsieDataProtector` for cookie values. `Write(value, purpose, lifetime, encrypt: true)` encrypts/authenticates (AES-256-GCM) by default; `encrypt: false` produces an HMAC-SHA256 signed value via `IElsieDataSigner`. `Read(cookieValue, purpose)` checks tamper, expiry and purpose and returns `ElsieCookieReadResult` with `Status` (`Success`, `Missing`, `Malformed`, `Tampered`, `Expired`, `PurposeMismatch`) instead of throwing. A cookie issued for one purpose is rejected by another feature.

## HSTS

`AddElsieHsts()` (or the fluent `.Hsts()`) adds `Strict-Transport-Security: max-age=31536000; includeSubDomains` on HTTPS responses only. Configure `ElsieHstsOptions.MaxAge`, `IncludeSubDomains`, `Preload` or `HeaderValue`; opt into `preload` only after confirming every subdomain is HTTPS-ready.

## Startup key validation

Before sockets bind, Elsie runs registered startup validators. Outside Development it fails clearly when cookie auth has no `TicketKey` (or uses `AllowInsecureDevelopmentKey`), JWT bearer has no `SigningKey`/`Authority`/`JwksUrl`, antiforgery has no `SigningKey` or cookie ticket key, or data protection would use an ephemeral key. Environment resolution: Generic Host `IHostEnvironment`, then `.EnvironmentName(...)`, then `DOTNET_ENVIRONMENT` / `ELSIE_ENVIRONMENT`, defaulting to `Production` for standalone `ElsieApp.Create`.

## Data protection

`AddElsieDataProtection()` registers `IElsieDataProtector` — AES-256-GCM with a versioned,
purpose-bound key ring for tokens, cookies, signed state and ids:

```csharp
services.AddElsieDataProtection(o =>
{
    o.ApplicationName = "orders";
    o.MasterKey = Convert.FromBase64String(config["DataProtection:Key"]!);
});

var tokens = sp.GetRequiredService<IElsieDataProtector>().ForPurpose("password-reset");
var payload = tokens.Protect(userId);
if (tokens.TryUnprotect(payload, out var value)) { /* trusted */ }
```

- Payloads are authenticated: tampering, truncation and foreign keys return `false` (never throw).
- `ForPurpose(...)` derives a separate key; a reset token cannot be replayed as an email token.
- Keys: `MasterKey` (shared 32-byte secret, best for multiple nodes), `KeyFilePath` (persisted
  ring with automatic rotation by `KeyLifetime`, retired keys still decrypt), or an ephemeral
  process key (tests/local only — `IsEphemeral` is true).
- Envelope: `version | keyId | nonce | tag | ciphertext`; the version byte is authenticated.

## Security headers

`AddElsieSecurityHeaders(...)` adds `ElsieSecurityHeadersMiddleware`: `X-Content-Type-Options`,
`X-Frame-Options`, `Referrer-Policy`, `Permissions-Policy`, `Cross-Origin-Opener-Policy`,
`Cross-Origin-Resource-Policy`, optional CSP/COEP, and `Strict-Transport-Security` on HTTPS only
(with `HstsPreload`). Every header can be disabled or replaced per option; `NoStoreErrors` adds
`Cache-Control: no-store` to 4xx/5xx responses.

## Endpoint authorization

`RequireAuthorization(...)` / `AllowAnonymous()` on `Map*` endpoints and groups attach metadata.
`AddElsieEndpointAuthorization()` (after `AddElsieAuth`) enforces it: anonymous requests are
challenged (401 or cookie login redirect), authenticated requests must pass every named policy
registered with `AddElsiePolicy(...)`. `AllowAnonymous()` always wins, and endpoints without the
metadata are untouched.

## See also

- [auth.md](auth.md)
- [endpoints.md](endpoints.md)
- [production-checklist.md](production-checklist.md)
- [hosting-and-aot.md](hosting-and-aot.md)
