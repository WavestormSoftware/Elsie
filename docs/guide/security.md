# Security basics

## What you will learn

- Hash passwords and verify them safely with `ElsiePasswordHasher`.
- Protect routes with cookie authentication and authorization gates.
- Turn on browser security headers and HSTS.
- Know which defaults fail safely in production and which need your attention.

## Packages

```bash
dotnet add package Elsie.Auth
```

## A complete cookie-auth app

This app hashes a demo password at startup, signs in a user with a cookie, protects `/me` with
`ElsieAuthGates.RequireAuthenticated()`, and applies baseline security headers. It reads
`ELSIE_TICKET_KEY` and `DOTNET_ENVIRONMENT` from the environment.

```csharp
using Elsie;
using Elsie.Auth;
using Elsie.Web;
using Microsoft.Extensions.DependencyInjection;

var environment = Environment.GetEnvironmentVariable("DOTNET_ENVIRONMENT") ?? "Development";
var ticketKey = Environment.GetEnvironmentVariable("ELSIE_TICKET_KEY");
var isDevelopment = string.Equals(environment, "Development", StringComparison.OrdinalIgnoreCase);

ElsieApp.Create(args)
    .EnvironmentName(environment)
    .Configure(o => o.ScanEntryAssembly = false)
    .Services(s =>
    {
        s.AddElsieAuth(o =>
        {
            o.Cookie = new ElsieCookieAuthOptions
            {
                CookieName = "elsie-auth",
                HttpOnly = true,
                Secure = !isDevelopment, // plain HTTP dev only; keep true behind HTTPS
                SameSite = ElsieSameSite.Lax,
                SlidingExpiration = true,
            };

            if (!string.IsNullOrWhiteSpace(ticketKey))
            {
                o.Cookie.TicketKeyFromString(ticketKey);
            }
            else if (isDevelopment)
            {
                o.Cookie.AllowInsecureDevelopmentKey = true; // Development only
            }
        });

        s.AddSingleton<ElsiePasswordHasher>();
        s.AddElsieSecurityHeaders();
        s.AddElsieHsts();
    })
    .Module<AccountModule>()
    .Module<ProfileModule>()
    .Run();

public sealed record LoginRequest(string Email, string Password);

public sealed class AccountModule : ElsieModule
{
    private const string DemoEmail = "ada@example.com";
    private readonly ElsiePasswordHasher _hasher;
    private string _demoHash;

    public AccountModule(ElsiePasswordHasher hasher)
    {
        _hasher = hasher;
        _demoHash = hasher.Hash("correct horse battery staple");
        Post("/login", (LoginRequest body, ElsieContext ctx) => LoginAsync(body, ctx));
        Post("/logout", async (ElsieContext ctx) =>
        {
            await ctx.SignOutAsync();
            return ElsieResults.NoContent();
        });
    }

    private async Task<ElsieResult> LoginAsync(LoginRequest body, ElsieContext ctx)
    {
        if (!string.Equals(body.Email, DemoEmail, StringComparison.OrdinalIgnoreCase))
        {
            _hasher.VerifyDummy(body.Password); // keep unknown-user timing similar
            return ElsieResult.Unauthorized("Invalid credentials.");
        }

        if (!_hasher.Verify(body.Password, _demoHash, out var needsRehash))
        {
            return ElsieResult.Unauthorized("Invalid credentials.");
        }

        if (needsRehash)
        {
            _demoHash = _hasher.Hash(body.Password);
        }

        await ctx.SignInCookieAsync(DemoEmail, roles: ["user"]);
        return ElsieResult.NoContent();
    }
}

public sealed class ProfileModule : ElsieModule
{
    public ProfileModule()
    {
        Use(ElsieAuthGates.RequireAuthenticated());
        Get("/me", (ElsieContext ctx) => ElsieResults.Ok(new
        {
            name = ctx.GetUser().Identity?.Name,
            authenticated = ctx.GetUser().Identity?.IsAuthenticated == true,
        }));
    }
}
```

Test the gates with `curl` and a cookie jar (use HTTPS or set `Secure = false` in Development):

```bash
curl -s -c cookies.txt -X POST http://127.0.0.1:5000/login \
  -H 'Content-Type: application/json' \
  -d '{"email":"ada@example.com","password":"correct horse battery staple"}'
curl -s -b cookies.txt http://127.0.0.1:5000/me
curl -s -o /dev/null -w '%{http_code}\n' http://127.0.0.1:5000/me   # 401 without a cookie
```

For browser cookie apps, combine this with `AddElsieAntiforgery()` and send the token on POST,
PUT, PATCH, and DELETE requests. `AddElsieAuth` also supports bearer JWT validation and named
policies; see [auth.md](../auth.md) for JWT, policies, OIDC helpers, and sign-in details.

## Authorization gates

Gates run in the middleware pipeline and can be module-scoped or app-wide:

```csharp
using System.Security.Claims;
using Elsie;
using Elsie.Auth;

public sealed class GatedModule : ElsieModule
{
    public GatedModule()
    {
        Use(ElsieAuthGates.RequireAuthenticated());
        Use(ElsieAuthGates.RequireRole("admin"));
        Use(ElsieAuthGates.RequireClaim(ClaimTypes.Name, "ada"));
        Use(ElsieAuthGates.RequirePolicy("admin"));
        Get("/secure", () => "ok");
    }
}
```

When authentication is configured, an anonymous request gets a **401** (or a redirect to
`ChallengeLoginPath` for cookie auth), and an authenticated user without the required role or claim
gets **403**. For API-key or simple header gates without the `Elsie.Auth` package:

```csharp
using Elsie;

public sealed class HeaderGatedModule : ElsieModule
{
    public HeaderGatedModule()
    {
        Use(ElsieAuth.RequireApiKey("dev-secret", onlyMutatingMethods: true));
        Use(ElsieAuth.RequireHeader("X-Tenant", "acme"));
        Get("/secure", () => "ok");
    }
}
```

## Passwords

`ElsiePasswordHasher` uses PBKDF2-HMAC-SHA256 with 600,000 iterations by default, a 16-byte random
salt per password, and a constant-time comparison. Store the encoded string as-is; it includes the
version, iterations, salt, and hash.

- Call `VerifyDummy(password)` when a user does not exist so unknown accounts take similar time.
- Call `Verify(password, encodedHash, out var needsRehash)` and rehash when `needsRehash` is true.
- Never log passwords or hashes, and never compare hashes with `==`.

## Headers, HSTS, and proxy settings

- `s.AddElsieSecurityHeaders()` adds `X-Content-Type-Options`, `X-Frame-Options`, `Referrer-Policy`,
  `Permissions-Policy`, and an optional CSP on responses. Set
  `ElsieSecurityHeadersOptions.ContentSecurityPolicy` when you serve HTML and want a CSP; use the
  `{nonce}` placeholder plus `ElsieCspNonce.Get(ctx)` for inline scripts.
- `AddElsieHsts()` adds `Strict-Transport-Security` on HTTPS responses. It is a no-op on plain HTTP.
  Add `preload` only when the domain is ready for it.
- Set `.Server(o => o.UseForwardedHeaders = true)` **only** behind a trusted reverse proxy that
  strips untrusted `X-Forwarded-*` headers. Otherwise clients can spoof scheme and IP.
- Keep `Secure = true`, `HttpOnly = true`, and `SameSite = Lax` or `Strict` on cookies in
  production. `AllowInsecureDevelopmentKey` is rejected outside Development.
- If you call `AddElsieDataProtection(...)`, configure a durable `MasterKey` or `KeyFilePath`.
  Startup rejects an ephemeral key in Production.
- Prefer TLS at a reverse proxy or configure HTTPS with a certificate on `.Listen("https://...")`.

## Next

Continue to [Data and migrations](data-and-migrations.md). Reference pages:
[security.md](../security.md), [auth.md](../auth.md), and [production-checklist.md](../production-checklist.md).
