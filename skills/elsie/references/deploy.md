# Deploy to production

Elsie apps publish as ordinary .NET 10 executables; they do not use Kestrel or ASP.NET hosting.

## Production host setup

```csharp
using Elsie;
using Elsie.HealthChecks;
using Elsie.Web;
using Microsoft.Extensions.DependencyInjection;

var metricsKey = Environment.GetEnvironmentVariable("METRICS_KEY");

var app = ElsieApp.Create(args)
    .EnvironmentName("Production")
    .ContentRoot(AppContext.BaseDirectory)
    .Configure(o => o.ScanEntryAssembly = false)
    .Listen("http://127.0.0.1:5000") // TLS is terminated by a reverse proxy
    .Compression()
    .UseRequestDeadline(TimeSpan.FromSeconds(30))
    .Server(o =>
    {
        o.MaxRequestBodyBytes = 10 * 1024 * 1024;
        o.MaxConcurrentConnections = 10_000;
        o.RequestBodyIdleTimeout = TimeSpan.FromSeconds(30);
        o.UseForwardedHeaders = true; // only behind a trusted proxy that strips client X-Forwarded-*
    })
    .Services(s =>
    {
        s.AddElsieSecurityHeaders();
        s.AddElsieHsts();
        s.AddElsieHealthChecks(o =>
        {
            o.AddCheck("self", () => ElsieHealthCheckResult.Healthy("up"), ElsieHealthCheckTags.Live);
            o.AddCheck("ready", () => ElsieHealthCheckResult.Healthy("accepting traffic"), ElsieHealthCheckTags.Ready);
        });
    })
    .Metrics("/metrics", o =>
    {
        o.AllowPredicate = ctx =>
            metricsKey is { Length: > 0 } &&
            string.Equals(ctx.Request.GetHeader("X-Metrics-Key"), metricsKey, StringComparison.Ordinal);
    })
    .Module<AppModule>();

app.Run();

public sealed class AppModule : ElsieModule
{
    public AppModule()
    {
        Get("/", () => "Hello, production!");
    }
}
```

## Secrets and configuration

- `DOTNET_ENVIRONMENT=Production` is the default for standalone `ElsieApp.Create`; set it explicitly in deployment units.
- Cookie auth: set `ELSIE_TICKET_KEY` and call `TicketKeyFromString(...)`. Never use `AllowInsecureDevelopmentKey` outside Development.
- Antiforgery: `ElsieAntiforgeryOptions.SigningKey` or the cookie ticket key must be provided.
- Data protection: use a durable `MasterKey` shared between instances or `KeyFilePath`.
- Metrics: set `METRICS_KEY` and send it in `X-Metrics-Key`; without a guard `/metrics` returns 404 in Production.
- Never commit connection strings, ticket keys, or signing keys.

## Publish and run

```bash
dotnet publish -c Release -o publish
# or self-contained:
dotnet publish -c Release -r linux-x64 --self-contained true -o publish
```

Run from the publish folder so relative content roots resolve:

```bash
cd publish
DOTNET_ENVIRONMENT=Production ELSIE_TICKET_KEY="$(openssl rand -base64 48)" \
  dotnet ElsieApp.dll --urls http://127.0.0.1:5000
```

`--urls` and `Elsie:Urls` override the listen address. Copy `Views/`, `wwwroot/`, and content files to publish output when the app uses them.

## Reverse proxy and TLS

Terminate TLS at nginx/Caddy and proxy to loopback HTTP. Enable HTTP/2 at the proxy. If Elsie terminates TLS itself use `.Listen("https://0.0.0.0:5001", https => ...)` with certificates from a secret store. Only enable forwarded headers behind a proxy you control.

## Database migrations

Apply migrations once per deployment (at startup in a single instance or as a release step); do not run concurrent migration runners.

## Health and observability

Expose health endpoints from `AddElsieHealthChecks` (live/ready checks) and keep metrics guarded. Check the production checklist in the repository `docs/production-checklist.md` when available.

## Local commands

- `dotnet build`
- `dotnet test`
- `elsie dev` (watch + `DOTNET_ENVIRONMENT=Development`)
- `elsie dev --no-watch`
- `elsie routes`
- `elsie routes --json`
- `elsie new Name [--api]` — scaffold an app
- `elsie skill` — copy this skill folder to `./.claude/skills/elsie`
