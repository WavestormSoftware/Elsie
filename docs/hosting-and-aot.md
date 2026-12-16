# Hosting and AOT

## Default host

**Package `Elsie`** (assembly/namespaces `Elsie.Web`) ships a custom TCP server (`ElsieApp`):

```csharp
ElsieApp.Run<App>(args);
// or
ElsieApp.Create(args)
    .Module<App>()
    .Listen("http://127.0.0.1:5000")
    .Run();
```

| API | Notes |
|-----|--------|
| `ElsieApp.Run` / `RunAsync` | Generic module or scan |
| `ElsieWeb.Run` | Thin wrapper over `ElsieApp` |
| `ElsieApp.Create(args)` | Fluent host builder |
| `.Listen(url)` / `.Listen(url, o => …)` | Bind endpoints; HTTPS needs a certificate |
| `.ContentRoot(path)` | Base for views/static relative paths |
| `.Server(o => …)` | Body/header/connection limits, forwarded headers |
| `.Logging(ILoggerFactory)` | Optional host logging |
| `.Compression()` | Optional gzip/br on eligible responses |
| `.OpenApi(...)` | OpenAPI JSON (+ optional Scalar/embedded UI) |
| `.StaticFiles(...)` | Built-in static file serving (stream, ETag, Range) |
| `.Services(...)` / `.Module<T>()` | MS.DI + modules |
| `CreateClient()` / `CreateHttpsClient()` | After `StartAsync` — HTTP vs HTTPS test clients |

Default listen (when none specified): `http://127.0.0.1:5000`.  
Override with `.Listen(...)` or `--urls http://…`.

### Unix domain sockets (HTTP/1.1)

```csharp
.Listen("http+unix:///run/elsie.sock")
// or
.Listen(url => { /* ... */ }) // Parse supports http+unix:///path and http://unix:/path
// or
_listen.Add(ElsieListenOptions.FromUnixSocketPath("/run/elsie.sock"));
```

TLS/HTTP/2 are not offered on UDS — terminate TLS on nginx/Caddy and proxy:

```nginx
upstream elsie { server unix:/run/elsie.sock; }
server {
  listen 443 ssl;
  location / { proxy_pass http://elsie; proxy_set_header Host $host; }
}
```

## Generic Host (`HostApplicationBuilder`)

Package `Elsie` references `Microsoft.Extensions.Hosting`. Use when you need config composition, hosted services, or host lifetime:

```csharp
var builder = Host.CreateApplicationBuilder(args);
// optional: appsettings / env / user-secrets already on builder.Configuration

builder.UseElsie(app => app
    .Configure(o => o.ScanEntryAssembly = false)
    .Module<App>()
    .HostedService<MyBackgroundWorker>() // optional IHostedService
    .Listen("http://127.0.0.1:5000")); // or set Elsie:Urls in config

await builder.Build().RunAsync();
```

| Config key | Effect |
|------------|--------|
| `Elsie:Urls` / `urls` | Listen URLs (`;`-separated), if no `.Listen` calls |
| `Elsie` section | Bound onto `ElsieOptions` |
| `Elsie:Server` section | Bound onto `ElsieServerOptions` via `IOptionsMonitor` — **hot-reloadable** |
| `Elsie:Cors` section | Bound onto `ElsieCorsConfigurationOptions` via `IOptionsMonitor` — **hot-reloadable** |

## Hot reload (IOptionsMonitor)

Server options bind through `IOptionsMonitor<ElsieServerOptions>` (section `Elsie:Server`) and CORS policies through
`ElsieCorsConfigurationOptions` (section `Elsie:Cors`, shape `Policies:<name>:Origins/Methods/Headers/…`). Config
changes (e.g. `appsettings.json` reloadOnChange, or `IConfigurationRoot.Reload()`) are applied to the live instances.

**Safe knob set (reload applies to new connections/requests):**

- server limits & timeouts — `MaxHeaderBytes`, `MaxRequestLineLength`, `MaxRequestBodyBytes`,
  `RequestHeadersTimeout`, `RequestBodyIdleTimeout`, `ConnectionIdleTimeout`, `DisableContinue`,
  `AbortRequestsOnClientDisconnect`, `UseForwardedHeaders`
- response compression — `EnableResponseCompression`, `CompressionMinBodyBytes`
- logging — `LogRequests`, `RequestLog.*`; request id — `RequestId.*`
- CORS origins/methods/headers via `Elsie:Cors`

**Not reloadable (startup/restart only):** routing, module registration, `ListenBacklog` / `MaxConcurrentConnections`
(listener + semaphore), TLS/listen endpoints, and rate-limit factory closures (captured at gate creation — the
middleware rewrite moves rate limiting to config-driven middleware).

Development environment enables `ElsieOptions.ShowExceptionDetails` (rich Development diagnostics page; see [development.md](development.md)). Production keeps generic 500 Problem Details even if the flag is set. `.Startup(o => ...)` / `Elsie:Server:Startup` controls the startup block; `.DevErrorPage(...)` / `AddElsieDevErrorPage(...)` controls the Diagnostics page.

## Observability

- **Structured request logs** (`ILogger` category `Elsie.Request`): request scope with `RequestId`, `Method`, `Route` (route template) and `TraceId`; one completion line with `Method`, `Route`, `StatusCode`, `DurationMs`, `ResponseBytes`, `RequestId`, `TraceId`. Configure with `ElsieServerOptions.RequestLog` (`Enabled`, `MinimumLevel`, `SlowRequestWarningThreshold`, opt-in `IncludeQueryString`/`IncludeHeaders`; sensitive headers stay redacted; bodies are never logged).
- **OpenTelemetry** (optional `Elsie.Extensions.OpenTelemetry`): `app.OpenTelemetry()` wires `TracerProvider` and `MeterProvider` for `ActivitySource("Elsie")` and `Meter("Elsie")`; spans are named `{METHOD} {routeTemplate}` (low cardinality) and carry status/duration/exception events. See [observability.md](observability.md).
- **W3C**: parses request `traceparent`/`tracestate`, starts child `Activity` (`ActivitySource("Elsie")`), echoes `traceparent` on the response.
- **Request ids**: `ElsieServerOptions.RequestId` chooses the header (`X-Request-Id` default), whether to accept incoming ids, and echoes the effective id (set `Enabled = false` to skip generation and the response header); safe incoming values or GUIDs are used.
- **Metrics** (`Meter("Elsie")` v`0.4.0`): `active_connections`, `connections_rejected`, `requests_total`, `http.server.request.duration` (ms), `active_requests`, request/response body size counters, `websocket.connections`. `app.Metrics("/metrics")` is open in Development and requires a bearer token/predicate or explicit `AllowAnonymous` in Production (otherwise 404).

## TLS and protocols

```csharp
.Listen("https://0.0.0.0:5001", https => https
    .CertificateFromPem("cert.pem", "key.pem")
    .WithProtocols(ElsieHttpProtocols.Http1AndHttp2))
```

- Default protocol: **HTTP/1.1**
- **HTTP/2**: opt-in via `ElsieHttpProtocols.Http2` / `Http1AndHttp2` (TLS + ALPN)
- HTTP/2 supports SETTINGS/HEADERS/CONTINUATION/DATA/PING/WINDOW_UPDATE/RST/GOAWAY, concurrent streams, HPACK static + literal (+ Huffman decode)
- HTTP/2 protocol checks: PING len=8 echo, SETTINGS ACK + duplicate-id reject, WINDOW_UPDATE bounds, pseudo-header rules, connection receive window updates, GOAWAY last-stream-id
- h2spec CI (Linux): `.github/workflows/h2spec.yml` + `tools/Elsie.H2SpecHost` is a **hard gate**: 119 tests, 118 passed, 1 skipped, 0 failed (the skip is h2spec's `6.9.2/2` probe, skipped when the test response body is under 5 bytes). Server push is not implemented (PUSH_PROMISE from clients is rejected); PRIORITY hints are validated but not used for scheduling running handlers yet
- Putting TLS termination on a reverse proxy and serving cleartext HTTP/1.1 is fully supported

## Server limits

```csharp
.Server(o =>
{
    o.MaxRequestBodyBytes = 5 * 1024 * 1024;
    o.MaxHeaderBytes = 32 * 1024;
    o.MaxConcurrentStreams = 100;
    o.MaxFrameSize = 16384;
    o.MaxConcurrentConnections = 10_000;
    o.RequestHeadersTimeout = TimeSpan.FromSeconds(30);
    o.RequestBodyIdleTimeout = TimeSpan.FromSeconds(30);
    o.ConnectionIdleTimeout = TimeSpan.FromMinutes(2); // keep-alive gap (0 = off)
    o.TcpKeepAlive = true; // OS keepalive; TcpKeepAliveTime / TcpKeepAliveInterval
    o.LogRequests = true;
})
.Compression()
.Logging(loggerFactory)
```

Bodies over the limit return **413** problem+json and close the connection.

HTTP/1.1 **Content-Length** bodies are streamed (not pre-buffered). Handlers that only
partially read the body still keep-alive — the host drains the remainder after the
response. Unknown-length `BodyWriter` responses use **chunked** transfer encoding;
known-length writers (e.g. static files with `Content-Length`) stream directly.
Body idle timeout during a handler read surfaces as **408** via `ElsieRequestException`.

## Reverse proxy / forwarded headers

Deploy TLS at nginx/Caddy and speak cleartext HTTP/1.1 to Elsie, **or** terminate TLS on Elsie.

When behind a trusted proxy, enable:

```csharp
.Server(o => o.UseForwardedHeaders = true)
```

This honors `X-Forwarded-For` (client IP), `X-Forwarded-Proto`, and `X-Forwarded-Host`.  
**Do not enable** on the public internet without a trusted proxy stripping client-supplied forwarded headers.

### Production profile (recommended)

```text
Client → TLS (proxy) → http://127.0.0.1:5000 (Elsie, UseForwardedHeaders)
```

## WebSockets

```csharp
Get("/ws", () => ElsieResult.WebSocket(async (ws, ct) =>
{
    var msg = await ws.ReceiveAsync(ct);
    if (msg?.MessageType == System.Net.WebSockets.WebSocketMessageType.Text)
        await ws.SendTextAsync("echo:" + msg.GetText(), ct);
}));
```

HTTP/1.1 upgrade only (H2 extended CONNECT later).

## Pipeline features

Features register middleware / host features; registration order in the pipeline matters
(see [middleware.md](middleware.md)):

- CORS: `AddElsieCors` → `ElsieCorsMiddleware` (preflight + ACAO)  
- Auth: `AddElsieAuth` → principal attacher + cookie/JWT gates  
- Static: `.StaticFiles` → `StaticFileMiddleware` (short-circuits before routes)  
- OpenAPI: `.OpenApi` on `ElsieApp` (served by the host before dispatch)  
- Health: `AddElsieHealthChecks` → `ElsieHealthCheckMiddleware`

## JSON source generation

Elsie uses **`System.Text.Json`**. For trimmed / AOT-friendly serialization:

```csharp
[JsonSerializable(typeof(Todo))]
[JsonSerializable(typeof(CreateTodo))]
internal partial class AppJsonContext : JsonSerializerContext;

ElsieApp.Create(args)
    .Configure(o =>
    {
        o.JsonSerializerOptions = new JsonSerializerOptions
        {
            TypeInfoResolver = AppJsonContext.Default
        };
    })
    // ...
    .Run();
```

Static `ElsieResult.Json` still uses **`ElsieJson.DefaultOptions`** unless you pass `options:` explicitly.

## Trimming / AOT guidance

| Area | Guidance |
|------|----------|
| Core routing | Expression trees / reflection at **startup** for route table; request path is match + dispatch |
| OpenAPI schemas | Reflection over DTO shapes at **document build** — keep document generation out of native AOT critical path or pregenerate |
| Views (Fluid) | Template parse/runtime — treat as non-AOT-first unless you validate your Fluid version's trim surface |
| BindQuery / BindRoute / BindJson | Reflection binders — prefer explicit accessors or source-gen DTOs for strict AOT |
| Modules | Concrete types registered in DI — avoid relying on entry-assembly scan under trim; use **`AddElsieModule<T>()`** |

Elsie does **not** currently ship a full native-AOT guarantee. Prefer:

1. Explicit module registration  
2. `ctx.Json` + `JsonSerializerContext`  
3. Avoid OpenAPI reflection in the trimmed published app if you hit linker warnings (serve a prebuilt document instead)

## AOT smoke + nightly quality gates

- `tools/Elsie.AotSmoke` is a standalone trimmed/AOT smoke app (not in `Elsie.sln`): `dotnet publish tools/Elsie.AotSmoke/Elsie.AotSmoke.csproj -c Release -r linux-x64 /p:PublishAot=true`, then run the binary — it boots the real host and asserts `GET /` works. Reflection-based `ElsieResult.Json` is a documented AOT limitation; the gate reports it without failing.
- `tests/Elsie.Fuzz` is a standalone black-box fuzzer/soak harness (not in `Elsie.sln`, nightly-only): raw-socket HTTP/1.1 byte soup, HTTP/2 frames + HPACK blocks, then a soak phase. It asserts no crashes (canary), no 5xx-internal responses, and bounded process working set. Run it with `--fuzz-only --seconds N`, `--soak-only --seconds N`, or `--seconds N` (50/50 split).
- `.github/workflows/nightly.yml` runs the fuzzer (10 min), the soak (30 min), and the AOT smoke on a nightly schedule + manual dispatch.

## Target framework

Libraries and samples target **`net10.0`** only.

## See also

- [getting-started.md](getting-started.md)
- [openapi.md](openapi.md)
- [testing.md](testing.md)
