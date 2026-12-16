# Security

Elsie auth has two layers: core `ElsieAuth` gates (API key/header/bearer/cookie) and the `Elsie.Auth` package (cookie tickets, JWT validation, principal gates, antiforgery, security headers, HSTS, password hashing). Never use ASP.NET Identity, `[Authorize]`, or `AddAuthentication`.

```bash
dotnet add package Elsie.Auth
```

## Cookie auth app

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
    public AccountModule(ElsiePasswordHasher hasher)
    {
        Post("/login", async (LoginRequest body, ElsieContext ctx) =>
        {
            if (!hasher.Verify(body.Password, hasher.Hash("demo"), out _))
            {
                hasher.VerifyDummy(body.Password);
                return ElsieResult.Unauthorized("Invalid credentials.");
            }

            await ctx.SignInCookieAsync(body.Email, roles: ["user"]);
            return ElsieResult.NoContent();
        });

        Post("/logout", async (ElsieContext ctx) =>
        {
            await ctx.SignOutAsync();
            return ElsieResults.NoContent();
        });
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

Production: `ELSIE_TICKET_KEY` must be a long random secret (`TicketKeyFromString`, at least 16 characters). Never set `AllowInsecureDevelopmentKey` or `Secure = false` outside Development. Startup fails in non-Development when cookie auth has no key.

## Gates

```csharp
Use(ElsieAuthGates.RequireAuthenticated());
Use(ElsieAuthGates.RequireRole("admin"));
Use(ElsieAuthGates.RequireClaim(ClaimTypes.Name, "ada"));
Use(ElsieAuthGates.RequirePolicy("admin"));
```

Core gates (no crypto):

```csharp
Use(ElsieAuth.RequireApiKey("dev-secret", onlyMutatingMethods: true));
Use(ElsieAuth.RequireHeader("X-Tenant", "acme"));
Use(ElsieAuth.RequireBearer(token => token == "ok"));
Use(ElsieAuth.RequireCookie("sid"));
```

Named policies: `o.AddElsiePolicy("admin", p => p.RequireRole("admin"))`. Unknown policy names fail at startup.

## JWT

Configure `o.JwtBearer = new ElsieJwtBearerOptions { Authority = "...", Audience = "api" }` for OIDC/JWKS discovery, or `Issuer`, `Audience`, `SigningKey` for a static key. Never enable `AllowHttpMetadata` outside development/tests.

## Passwords

`ElsiePasswordHasher` provides `Hash(password)` and `Verify(password, hash, out bool needsRehash)`. Call `VerifyDummy(password)` for unknown users to keep timing similar. Rehash when `needsRehash` is true.

## Antiforgery and headers

- Global CSRF protection: `s.AddElsieAntiforgery()`; production needs `ElsieAntiforgeryOptions.SigningKey` or the cookie ticket key.
- Forms: `ctx.GetAntiforgeryToken()` in a hidden `__RequestVerificationToken` field; JS clients send `X-CSRF-TOKEN`.
- Headers: `s.AddElsieSecurityHeaders()` and `s.AddElsieHsts()` (HSTS only over HTTPS).
- Data protection: durable `MasterKey` shared across instances or `KeyFilePath`; never auto-generated ephemeral keys in production.
- Do not trust `X-Forwarded-*` unless directly behind a trusted proxy that strips client headers; then set `o.UseForwardedHeaders = true`.
- Keep `/metrics` guarded with a key predicate in production.
