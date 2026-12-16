# Observability

Elsie emits OpenTelemetry-compatible traces and metrics, structured request logs, and
per-request correlation ids. The core host and `Elsie.Core` stay free of OpenTelemetry
dependencies; add the optional extension package for SDK wiring.

## One-line setup

```bash
dotnet add package Elsie.Extensions.OpenTelemetry
```

Add the namespace and one call to the host:

```csharp
using Elsie.OpenTelemetry;
using Elsie.Web;

var app = ElsieApp.Create(args)
    .Logging(loggerFactory) // structured request logs (optional when using Generic Host logging)
    .OpenTelemetry()        // traces + metrics for ActivitySource("Elsie") / Meter("Elsie")
    .Listen("http://127.0.0.1:5000");

await app.RunAsync();
```

`OpenTelemetry()` registers `TracerProvider` and `MeterProvider` singletons and creates them at
startup. With no exporter configured it still runs cleanly (useful in tests and local runs); add
an exporter or processor when you are ready to ship signals:

```bash
dotnet add package OpenTelemetry.Exporter.OpenTelemetryProtocol
```

```csharp
using Elsie.OpenTelemetry;
using OpenTelemetry.Metrics;
using OpenTelemetry.Trace;

app.OpenTelemetry(o =>
{
    o.ConfigureTracing = b => b.AddOtlpExporter();
    o.ConfigureMetrics = b => b.AddOtlpExporter();
});
```

Use `ConfigureTracing` / `ConfigureMetrics` for any SDK processor, reader or exporter, for example
`b => b.AddProcessor(new MyActivityProcessor())` (a `BaseProcessor<Activity>`) or
`b => b.AddReader(new BaseExportingMetricReader(new MyMetricExporter()))`. Set
`o.EnableTracing = false` or `o.EnableMetrics = false` to disable one side.

### What is emitted

- **Traces** (`ActivitySource("Elsie")`): one server span per request.
  - Span name: `"{METHOD} {routeTemplate}"` or `"{METHOD} (unmatched)"`; the raw request path is
    never used as the span name or route tag.
  - Tags: `http.method`, `http.request.method`, `http.route`, `http.status_code`,
    `http.response.status_code`, `elsie.duration_ms`, `elsie.trace_id`.
  - Exceptions: recorded as `exception` events (`exception.type`, `exception.message`,
    `exception.stacktrace`) and span status `Error` on 5xx.
  - Incoming W3C `traceparent` / `tracestate` are honored; the response carries `traceparent`
    (and `tracestate` when present).
- **Metrics** (`Meter("Elsie")` v`0.4.0`): the built-in instruments are reported through the
  meter provider: `elsie.requests_total`, `elsie.http.server.request.duration` (ms),
  `elsie.active_requests`, `elsie.active_connections`, `elsie.connections_rejected`,
  `elsie.http.server.request.body.size`, `elsie.http.server.response.body.size`,
  `elsie.websocket.connections`. Request metrics use the low-cardinality route template (or
  `(unmatched)`).

## Structured request logging

Logging is emitted under category `Elsie.Request` when a logger factory is configured with
`.Logging(loggerFactory)` or Generic Host logging.

Each request runs inside a log scope with these fields:

| Scope field | Value |
|-------------|-------|
| `RequestId` | Effective request id (see below) |
| `Method` | HTTP method |
| `Route` | Route template, or `(unmatched)` |
| `TraceId` | Current W3C trace id, when tracing is active |

One completion line is emitted per request with structured fields `Method`, `Route`,
`StatusCode`, `DurationMs`, `ResponseBytes`, `RequestId`, `TraceId`, and optional `QueryString`
and `Headers`:

```text
HTTP GET /users/{id} 200 1.234ms bytes=87 request_id=... trace_id=... query=(null) headers=(null)
```

By default query strings, request headers, request bodies and response bodies are **not**
logged. Response bodies are never logged by the host.

Configure the access log with `.Server(o => ...)`:

```csharp
.Server(o =>
{
    o.LogRequests = true;                                   // legacy switch; default true
    o.RequestLog.Enabled = true;                            // default true
    o.RequestLog.MinimumLevel = LogLevel.Information;       // Warning = slow requests only; None = off
    o.RequestLog.SlowRequestWarningThreshold = TimeSpan.FromSeconds(1); // null/0 disables
    o.RequestLog.IncludeQueryString = false;                // opt-in; often contains tokens/PII
    o.RequestLog.IncludeHeaders = false;                    // opt-in; sensitive headers stay [redacted]
})
```

- Normal requests log at `Information`; requests slower than
  `SlowRequestWarningThreshold` log at `Warning`.
- `MinimumLevel` is a threshold: `Warning` suppresses normal requests and keeps slow warnings;
  `None` disables completion lines.
- `IncludeQueryString = true` appends the raw query string. `IncludeHeaders = true` appends
  request headers; `Authorization`, `Proxy-Authorization`, `Cookie`, `Set-Cookie`, `X-Api-Key`,
  `Api-Key` and `X-Auth-Token` are always **[redacted]**.
- Unhandled exceptions log one `Error` line with the same request scope fields. In Development the
default handler renders the diagnostics page (see [development.md](development.md)) and the request
still emits exactly one completion line — never a second access line.
- The console host prints an aligned completion line per request (`GET /ping 200 1.2 ms`) with
status color-coded by class on interactive terminals. Startup/request informational output honors
`Logging:LogLevel` (`Warning` or `None` quiets it) and the startup block can be disabled via
`.Startup(o => o.Enabled = false)` / `Elsie:Server:Startup:Enabled = false`.

## Request ids

The host keeps the existing default behavior and makes it configurable:

```csharp
.Server(o =>
{
    o.RequestId.HeaderName = "X-Request-Id";            // response header and primary incoming header
    o.RequestId.AcceptIncomingHeader = true;            // false = always generate
    o.RequestId.AcceptCorrelationIdHeader = true;       // fallback to X-Correlation-Id
    o.RequestId.AlignWithTraceIdWhenParented = true;    // keep W3C traceparent behavior
    o.RequestId.Enabled = true;                         // false = skip generation and response header
})
```

- Default: accept a safe incoming `X-Request-Id` (fallback `X-Correlation-Id`), otherwise generate
  a 32-character GUID (`N` format).
- Invalid incoming values (non-ASCII letters/digits/`- _ . :`, empty, or over 128 chars) are
  replaced with a generated id.
- The effective id is available as `ctx.Request.TraceIdentifier` and is **always echoed** on the
  configured response header (even if a handler sets a value on that header), unless
  `Enabled = false` is set to skip request-id generation and response header handling entirely.
- With an incoming `traceparent` parent, the request id aligns to the trace id by default to match
  previous releases; set `AlignWithTraceIdWhenParented = false` to keep an incoming request id.

## Prometheus `/metrics` guard

`app.Metrics("/metrics")` serves Prometheus text from the built-in `Elsie` meter. To keep metrics
from leaking by default, the endpoint is open only in `Development`:

```csharp
// Development: open by default.
.Metrics("/metrics")

// Production with a bearer token:
.Metrics("/metrics", o => o.BearerToken = config["Metrics:Token"]!)

// Production with an allow-list predicate (for example an internal proxy header or RemoteIp):
.Metrics("/metrics", o => o.AllowPredicate = ctx =>
    string.Equals(ctx.Request.GetHeader("X-Internal"), "yes", StringComparison.Ordinal))

// Explicit opt-in to public metrics (not recommended):
.Metrics("/metrics", o => o.AllowAnonymous = true)
```

- Missing or wrong bearer token → **401** problem+json with `WWW-Authenticate: Bearer`
  (custom header name via `o.HeaderName`; token compare is constant-time).
- Predicate returns false → **404** problem+json.
- Production with no guard configured → **404** problem+json; the metrics body is never rendered.
- `BearerToken` and `AllowPredicate` can be combined (token checked first, then the predicate).
- The host does not open a separate internal metrics port. Restrict `/metrics` with a predicate
  (`ctx.Request.RemoteIp`, an internal header) and network policy, or expose a loopback/proxy-only
  listener and scrape it from the internal network.

## Production changes checklist

- Add the OTLP exporter wiring above and point it at your collector; test without an exporter
  first if needed (`app.OpenTelemetry()`).
- Keep `RequestLog.MinimumLevel = LogLevel.Warning` (or lower if you need every request) and tune
  `SlowRequestWarningThreshold`; leave `IncludeQueryString` and `IncludeHeaders` off unless
  required.
- Choose `RequestId.HeaderName` to match your proxy/ingress correlation header; disable
  `AcceptIncomingHeader` if clients must not choose their own id.
- Configure a `/metrics` bearer token or predicate; never use `AllowAnonymous` on a public
  listener. Scrape over TLS/private network.
- Ship logs, traces and metrics to your backend; `TraceId` links request log lines to spans.
- Standalone `ElsieApp.Create` defaults to `Production`; use `.EnvironmentName("Development")`
  locally (as in the `/metrics` example above).
