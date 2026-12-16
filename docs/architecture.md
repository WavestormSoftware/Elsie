# Architecture

Elsie is a **host-agnostic core** plus a **custom HTTP host** (no ASP.NET).

## Packages

| Package | Role |
|---------|------|
| **Elsie** | HTTP host (`ElsieApp`, assembly `Elsie.Web.dll`) |
| **Elsie.Core** | Modules, routing, dispatcher, results, health, rate limit |
| **Elsie.Auth** | Cookie/JWT, antiforgery, OIDC helpers |
| **Elsie.Cors** | CORS preflight + ACAO |
| **Elsie.Views** | Fluid/Liquid |
| **Elsie.Validation** | DataAnnotations → `IElsieValidator` |
| **Elsie.Testing** | In-memory + loopback hosts for app tests |
| **Elsie.Cli** | Global tool (`elsie new` / `dev` / `routes`), templates embedded from `templates/` |

## Request lifecycle

```text
TCP accept (+ optional TLS/ALPN)
  → HTTP/1.1 parse  or  HTTP/2 streams (experimental subset)
  → HostDispatch
       OpenAPI (short-circuit)
       Principal attachers (Auth)
       ElsieDispatcher
         RouteTable.Lookup (populates RouteValues)
         app middleware pipeline → module middleware → handler
         terminal ElsieExceptionHandlerMiddleware (ElsieRequestException → problem,
         ExceptionHandler → safe 500, or rethrow)
  → ElsieHttpResponse.FromDispatch
  → optional compression, X-Request-Id
  → write status/headers/body (or WebSocket upgrade)
```

## Design rules

- Core never references the host.
- Modules are **singletons** — resolve scoped services from `ctx.Services`.
- Single materialize path: `ElsieHttpResponse.FromDispatch`.
- MS.DI only; `ValidateScopes` on the host.
- Security defaults: no XFF unless opted in; cookie tickets require a key; rate limit does not trust XFF by default.
- Cookie/antiforgery `SameSite` uses core `ElsieSameSite` (not an Auth-local enum).
- Package id **`Elsie`** is the host; assembly remains `Elsie.Web.dll`. Do not publish package id `Elsie.Web`.

## Observability

- `ActivitySource("Elsie")` around dispatch (span name = method + route template, never raw path)
- `Meter("Elsie")` — connections, rejections, request totals/duration/body sizes
- Optional `ILoggerFactory` via `.Logging(...)` — request scope + one structured completion line
- Request `TraceIdentifier` from configurable incoming header (default `X-Request-Id`) or generated, echoed on the configured header
- Optional `Elsie.Extensions.OpenTelemetry` wires SDK providers and exporters; core has no OpenTelemetry dependency
- `/metrics` Prometheus endpoint requires a bearer token, predicate or explicit opt-in outside Development

## HTTP/2

HTTP/2 (RFC 9113) is h2spec-clean for the generic and `http2/3`–`http2/8` suites: 118 passed,
1 skipped, 0 failed in `.github/workflows/h2spec.yml` (now a hard gate). The skipped test is
h2spec's `6.9.2/2`, which the tool skips when the probe response body is shorter than 5 bytes.
Features: SETTINGS/HEADERS/CONTINUATION/DATA/PING/WINDOW_UPDATE/RST/GOAWAY/RST_STREAM framing,
concurrent streams, stream-state enforcement, flow control, content-length validation, strict
HPACK decoding (dynamic table, Huffman validation, table-size-update ordering, malformed blocks
→ COMPRESSION_ERROR), and per-stream cancellation on RST_STREAM/connection close. Server push is
not implemented (PUSH_PROMISE from clients is rejected; PRIORITY hints are accepted/validated).
