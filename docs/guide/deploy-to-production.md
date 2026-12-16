# Deploy to production

## What you will learn

- Publish the app and run it as a service behind TLS.
- Enable transport, headers, limits, health checks, and guarded metrics.
- Keep secrets and environment settings out of source control.
- Walk the production checklist before going live.

## A production host setup

The example below runs on loopback behind a reverse proxy that terminates TLS, enables request
deadlines, compression, security headers, HSTS, health checks, and guarded Prometheus metrics.
It uses only built-in packages.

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
    .Listen("http://127.0.0.1:5000") // TLS is terminated by the reverse proxy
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

Add authentication, sessions, and data registration from the earlier guide pages as needed. In
production, read every secret from the environment or a secret store:

- `DOTNET_ENVIRONMENT=Production` is the default for standalone `ElsieApp.Create`; keep it explicit.
- Cookie auth needs `ELSIE_TICKET_KEY` and `TicketKeyFromString(...)`; never set
  `AllowInsecureDevelopmentKey` outside Development.
- Antiforgery needs `ElsieAntiforgeryOptions.SigningKey` or `ElsieAuthOptions.Cookie.TicketKey`.
- Data protection needs a durable `MasterKey` shared between instances or `KeyFilePath`.
- Set `METRICS_KEY` to a random value and send it in `X-Metrics-Key` when scraping `/metrics`.
  Without a guard, `/metrics` returns **404** in Production.
- Call `.Listen("https://0.0.0.0:5001", https => ...)` instead if Elsie terminates TLS itself.

## Publish

Build and publish a framework-dependent release (the target machine needs the .NET 10 runtime):

```bash
dotnet publish -c Release -o publish
```

Or publish self-contained for a specific runtime:

```bash
dotnet publish -c Release -r linux-x64 --self-contained true -o publish
```

The published folder contains the app DLL, its dependencies, `appsettings.json` if present, and
copied content such as `Views/` and `wwwroot/` when marked as content. Run the app from that
folder so relative paths resolve against the content root:

```bash
cd publish
DOTNET_ENVIRONMENT=Production ELSIE_TICKET_KEY="$(openssl rand -base64 48)" \
  dotnet ElsieApp.dll --urls http://127.0.0.1:5000
```

`--urls` overrides the listen address; `Elsie:Urls` in configuration works as well. The executable
`./ElsieApp` is also produced. Apply database migrations before starting or at startup once per
deployment; do not run concurrent migration runners.

## Reverse proxy and TLS

Put nginx or Caddy in front and terminate TLS there, then proxy to loopback HTTP/1.1. An nginx
server block:

```nginx
server {
    listen 443 ssl;
    http2 on;
    server_name example.com;

    ssl_certificate     /etc/letsencrypt/live/example.com/fullchain.pem;
    ssl_certificate_key /etc/letsencrypt/live/example.com/privkey.pem;

    location / {
        proxy_pass http://127.0.0.1:5000;
        proxy_http_version 1.1;
        proxy_set_header Host $host;
        proxy_set_header X-Forwarded-For $proxy_add_x_forwarded_for;
        proxy_set_header X-Forwarded-Proto $scheme;
        proxy_set_header X-Forwarded-Host $host;
        proxy_set_header Upgrade $http_upgrade;
        proxy_set_header Connection "upgrade";
        proxy_buffering off; # keep SSE and streaming responses unbuffered
    }
}

server {
    listen 80;
    server_name example.com;
    return 301 https://$host$request_uri;
}
```

The proxy must strip client-supplied `X-Forwarded-*` headers before adding its own. Enable
`UseForwardedHeaders` only when that is true. For WebSockets, keep the `Upgrade` and `Connection`
headers and allow long-lived connections in the proxy timeouts.

## Run as a systemd service

```ini
# /etc/systemd/system/elsie-app.service
[Unit]
Description=Elsie app
After=network.target

[Service]
WorkingDirectory=/srv/elsie
ExecStart=/usr/bin/dotnet /srv/elsie/ElsieApp.dll --urls http://127.0.0.1:5000
Environment=DOTNET_ENVIRONMENT=Production
EnvironmentFile=/etc/elsie/elsie.env
Restart=always
RestartSec=5
KillSignal=SIGTERM

[Install]
WantedBy=multi-user.target
```

Create `/etc/elsie/elsie.env` with permissions `600` containing the secrets and `METRICS_KEY`,
then enable and start the unit:

```bash
sudo systemctl daemon-reload
sudo systemctl enable --now elsie-app
curl -fsS http://127.0.0.1:5000/healthz/live
```

SIGTERM triggers graceful shutdown; the server drains connections and stops the background workers.

## Production checklist

- [ ] `dotnet add package Elsie` (host + `Elsie.Core`); target `net10.0`.
- [ ] Explicit modules: `ScanEntryAssembly = false` and `.Module<T>()` in multi-assembly apps.
- [ ] `DOTNET_ENVIRONMENT=Production` or `.EnvironmentName("Production")`.
- [ ] TLS at a reverse proxy or on Elsie `.Listen("https://...")`; only set
      `UseForwardedHeaders = true` behind a trusted proxy that strips untrusted headers.
- [ ] Cookie auth has a strong `TicketKey` from an environment variable or secret store; never use
      `AllowInsecureDevelopmentKey` in production.
- [ ] Passwords use `ElsiePasswordHasher`; call `VerifyDummy` for unknown users and rehash when
      `Verify(..., out needsRehash)` says so.
- [ ] Browser cookie apps use `AddElsieAntiforgery()` (global gate by default) and keep cookies
      `Secure`, `HttpOnly`, and `SameSite` set appropriately.
- [ ] HSTS is enabled with `AddElsieHsts()` and a 1-year max-age; add `preload` only when ready.
- [ ] Security headers are enabled (`AddElsieSecurityHeaders()`), and a CSP is set for HTML pages.
- [ ] Data protection (if used) has a durable `MasterKey` or `KeyFilePath`.
- [ ] Sessions and cache: use Redis when more than one server runs; share one multiplexer; set a
      short timeout and decide on the fallback policy.
- [ ] Server limits are set for your traffic: `MaxRequestBodyBytes`, `MaxConcurrentConnections`,
      `MaxConnectionsPerIp` (only if safe for NAT), `RequestBodyIdleTimeout`, and keep-alive caps.
- [ ] `Compression()` is enabled for large JSON/HTML responses; SSE stays uncompressed.
- [ ] `UseRequestDeadline(...)` is set so slow handlers return 408 and release resources.
- [ ] Health checks exist on `/healthz`, `/healthz/live`, and `/healthz/ready` for the orchestrator.
- [ ] `/metrics` is guarded by a bearer token or allow-list predicate; it is 404 in Production by
      default. Never set `AllowAnonymous` on a public listener.
- [ ] Structured request logs are shipped; consider `Elsie.Extensions.OpenTelemetry` for traces and
      metrics with an OTLP exporter. Keep exception details off outside Development.
- [ ] Migrations run once during deploy or startup; back up the database before migrating.
- [ ] Static files are served from a content root outside secrets; uploaded files are not in it.
- [ ] OpenAPI UI is limited to trusted users or prebuilt; AOT/trimming builds are tested separately
      (Elsie does not promise full native AOT coverage).
- [ ] Load-test request limits and body sizes under realistic traffic.
- [ ] Pin package versions and monitor dependency updates.

## Next

You have completed the guide. Use the reference docs starting at
[architecture.md](../architecture.md) or [production.md](../production.md) for the full option
matrix, and the generated API reference for exact signatures. If something behaves differently
from this guide, the reference page for that topic is the source of truth.
