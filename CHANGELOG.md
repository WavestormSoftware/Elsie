# Changelog

All notable changes to this project are documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

Elsie is **unreleased** software; prereleases may include breaking API changes.

## [0.6.0-beta.1] — 2026-12-16

Feature release: one handler model, enforced endpoint policies, HTTP standards conformance,
caching/ranges, cookies and sessions, versioning, API-key auth, scheduled jobs and metrics,
developer tooling, and benchmark/fast-path quality work.

### Added
- **Coding agents (MCP, skill, agent entry files)**: new root `AGENTS.md` (handler model, 15 rules against ASP.NET-style code, layout, exact commands, docs/API map, common-mistakes table) with thin `CLAUDE.md` and `.github/copilot-instructions.md` pointers, plus a test that checks every API name mentioned in `AGENTS.md` against the built assemblies. New `src/Elsie.Mcp` .NET tool/NuGet package (`elsie-mcp`) implements MCP over stdio with hand-rolled JSON-RPC 2.0 and no third-party dependencies: initialize/ping/tools/list/tools/call plus correct notification handling, and tools `elsie_search_docs`, `elsie_get_doc`, `elsie_search_api`, `elsie_get_api`, `elsie_scaffold`, and `elsie_route_examples`. Docs, templates, and compact API data generated from the built Release assemblies and XML docs are embedded in the package, so it works offline without a checkout; `--print-config` prints the Claude/Codex JSON. `tools/Elsie.DocsGen` now also generates deterministic `llms.txt` and `llms-full.txt` into the site root and repo root. New self-contained `skills/elsie` (`SKILL.md`, `references/` for routing/views/data/security/testing/deploy, `checklist.md`); new `elsie skill [target] [--force]` CLI command copies it to `.claude/skills/elsie` by default. New `docs/mcp.md`, README “Using Elsie with coding agents”, and `tests/Elsie.Mcp.Tests`/DocsGen/CLI tests for protocol handshake, tool schemas/validation/search, `llms.txt` format, `AGENTS.md` API check, and skill copy.
- **Documentation guide and site**: new linear guide in `docs/guide/` (14 pages + index: getting started, routing and handlers, views and templates, static files, JSON APIs and Problem Details, forms and antiforgery, sessions and flash, security basics, data and migrations, caching, background jobs, realtime, testing, deploy to production) with runnable examples and links to the reference docs. Added XML documentation to all public API members (CS1591 enabled), a no-third-party-dependencies generator `tools/Elsie.DocsGen` that builds a static documentation site in `site/` (guide, reference docs, per-namespace and per-type API pages, search index, sidebar, code copy buttons, light/dark theme, responsive layout), and checks that fail the build on missing public API docs or broken internal links. CI builds and uploads the site; a separate `docs-pages` workflow deploys it to GitHub Pages from `main` once Pages is enabled. New `tests/Elsie.DocsGen.Tests` cover Markdown parsing, link rewriting, API page generation, search index shape, and broken-link checks. Fixed two reference-doc errors found while writing the guide (`docs/getting-started.md` framework target and `docs/background-jobs-and-localization.md` scheduler registration/`Accepted` example) and documented `[FromServices]` in the `docs/endpoints.md` handler example.
- **Development experience**: rich Development-only HTML error page for unhandled exceptions (exception type/message + inner chain, full stack trace with Elsie frames highlighted, file/line and cached source snippets with missing/unreadable-file fallback, request method/path/query/headers with cookie/authorization/API-key/token names redacted, matched route/handler/endpoint name, request id, self-contained inline CSS with dark/light `prefers-color-scheme`, no scripts/external requests, all values HTML-encoded). Also renders for early failures before routing using known request data. Production remains the generic RFC 9457 500 Problem Details response and never renders details. Opt out with `AddElsieDevErrorPage(o => o.Enabled = false)` or `.DevErrorPage(o => o.Enabled = false)`. Clean startup block in order (app name/version banner, environment, listening URLs, route summary by method or full table via `--verbose` / `Elsie:Server:Startup:VerboseRoutes`, Ready with startup time), with plain-HTTP-in-Production and no-routes warnings, disable via `.Startup(o => o.Enabled = false)` / `Elsie:Server:Startup:Enabled=false`, LogLevel respected, and no duplicate listening lines. Aligned, status-class color-coded single request completion line per request (errors print once). New [docs/development.md](docs/development.md).
- **CLI (`Elsie.Cli`)**: new .NET global tool with command name `elsie` and no third-party dependencies. `elsie new <name>` scaffolds the embedded `elsie` or `elsie-api` templates (`--template`/`-t`, `--api`, `--output`/`-o`, `--force`, non-empty folder protection) and prints the restore/run commands; `elsie dev` runs `dotnet watch` with friendly URL/environment/rebuild output, passes arguments after `--`, supports `--no-watch`, defaults to Development, reports port conflicts plainly, and kills the child process tree on exit/Ctrl+C; `elsie routes` lists routes grouped and sorted (`--json` supported) by running apps in a no-listener route-listing mode. Core/host additions: `ElsieApp.RoutesOnly()`, `ElsieRouteListingProtocol` markers/env var, and `RouteDescriptor.HandlerName`/`SourceFile` captured at registration. New [docs/cli.md](docs/cli.md); CI packs `Elsie.Cli` with the release packages.
- **Data layer (`Elsie.Data`)**: plain ADO.NET connection factory and scoped `IElsieDb` (one lazy connection per scope, `UseConnection` for a caller-supplied connection), async `ExecuteAsync`/`ExecuteScalarAsync<T>`/`QueryAsync<T>`/`QueryFirstAsync<T>`/`QuerySingleAsync<T>`/`QuerySingleOrDefaultAsync<T>`, object/params parameter binding, cached mapping (case/underscore-insensitive, configurable `ColumnPrefix`, records/classes/tuples/scalars, clear `ElsieDataMappingException`), statement timeouts with `ElsieDbCommandException` (command text, parameters, redaction via `HideParameterValues`), transactions with `TransactionAsync`/`BeginTransactionAsync` and nested savepoints, and a numbered migration runner (SQL or class migrations, numeric id ordering, per-migration transactions, journal table, dry run, idempotent re-run). New `Elsie.Data.Sqlite` package adds SQLite registration using `Microsoft.Data.Sqlite` only in that package; new `samples/Elsie.Sample.Data` and [docs/data.md](docs/data.md).
- **Redis app sessions**: `RedisElsieSessionDataStore` in `Elsie.Extensions.Redis` implements `IElsieSessionDataStore` for `ctx.Session()` under `{KeyPrefix}app-session:{id}`; `AddElsieRedis` registers it alongside cache/output cache and `AddElsieRedisSessionDataStore` registers it alone. See [docs/sessions.md](docs/sessions.md).
- **Caching and shared state**: new general app cache `IElsieCache` (`Elsie.Caching`) with `AddElsieCache()` / `ElsieApp.Cache()` and the bounded in-memory default `InMemoryElsieCache` (LRU by entries/bytes, background cleanup sweep, TTL, case-insensitive tag invalidation, stampede-safe single-flight `GetOrCreateAsync`). New optional `Elsie.Extensions.Redis` package with `RedisElsieCache` and `RedisOutputCacheStore` (TTL, tags, key prefix, bounded timeouts with `ElsieCacheUnavailableException` or in-memory fallback, distributed lock-based get-or-create, shared `IConnectionMultiplexer` via `AddElsieRedis`/`AddElsieRedisCache`/`AddElsieRedisOutputCache`). `IOutputCacheStore` gains a default `SetWithTtlAsync` implementation and the middleware uses it so distributed stores honor endpoint duration. `RedisSessionStore` now has an internal executor seam with fake tests (TTL, sliding renewal, removal, concurrent writes, timeout) and the auth attacher respects `Cookie.SlidingExpiration`; `RedisSessionStore` timeouts now bound hanging operations. New [docs/caching.md](docs/caching.md) and [docs/sessions.md](docs/sessions.md).
- **Observability**: optional `Elsie.Extensions.OpenTelemetry` package (`app.OpenTelemetry()` / `AddElsieOpenTelemetry`) wires `TracerProvider` and `MeterProvider` for `ActivitySource("Elsie")` and `Meter("Elsie")`, with low-cardinality span names `{METHOD} {routeTemplate}`, method/route/status/duration tags, exception events, and `ConfigureTracing`/`ConfigureMetrics` hooks for processors/exporters; works with no exporter configured. Structured request logging adds a request scope (`RequestId`, `Method`, `Route`, `TraceId`) and one completion line (`StatusCode`, `DurationMs`, `ResponseBytes`) controlled by `ElsieServerOptions.RequestLog` (`Enabled`, `MinimumLevel`, `SlowRequestWarningThreshold`, opt-in `IncludeQueryString`/`IncludeHeaders`; bodies never logged). Request ids are configurable via `ElsieServerOptions.RequestId` (`HeaderName`, `AcceptIncomingHeader`, `AcceptCorrelationIdHeader`, `AlignWithTraceIdWhenParented`) and always echoed. `ElsieRequest.RouteTemplate` exposes the matched route template. `/metrics` now accepts `ElsieMetricsEndpointOptions` (bearer token, allow-list predicate, explicit `AllowAnonymous`) and returns 401/404 instead of serving in Production without a guard. New [docs/observability.md](docs/observability.md).
- **Password hashing**: `ElsiePasswordHasher` (PBKDF2-HMAC-SHA256, default 600,000 iterations, 16-byte random salt, versioned `Elsie.PBKDF2-SHA256.v1$iterations$salt$hash` format, constant-time verify, `NeedsRehash`, `VerifyDummy`). The Dashboard sample now uses it.
- **Signed/encrypted cookies**: `ElsieSecureCookie` writes and reads tamper-resistant cookie values over `IElsieDataProtector` with purpose binding, expiry, encrypted (default) or HMAC-signed mode (`IElsieDataSigner` on `ElsieDataProtector`), and non-throwing failure statuses (`Missing`, `Malformed`, `Tampered`, `Expired`, `PurposeMismatch`).
- **Safe-default helpers**: opt-in `AddElsieHsts()` / `ElsieApp.Hsts()` with a one-year includeSubDomains preset; `AddElsieAntiforgery()` now enforces CSRF globally by default (`ApplyGlobally`); startup validators reject missing production keys for cookie auth, JWT, antiforgery and data protection.
- **Multipart upload API hardening**: `ElsieFormCollection.Get` and `GetFile` aliases, strict malformed-multipart detection (missing boundary / closing boundary / malformed part headers / missing field name), Problem Details with **413** for body/file/count limits and **400** for malformed input, **415** for non-form content types, and temp-file cleanup when a later part fails to parse. `ElsieOptions.MaxBindBodySize`, `MaxFormFileBytes`, `MaxFormFiles` and `MultipartMemoryThresholdBytes` are enforced consistently.
- **First-class SSE polish**: `ElsieResult.ServerSentEvents` sets `Cache-Control: no-cache` and `X-Accel-Buffering: no`; `ElsieSseWriter` validates `id`/`event`/comment values against CR/LF (ids also NUL), rejects negative `retry` in the event overload, and splits `data` on LF/CRLF/CR. HTTP/1.1 keeps the disconnect watcher alive through streaming responses, and HTTP/3 uses a per-stream cancellation token cancelled when the client aborts the stream (`WritesClosed`); SSE handlers now receive a cancellation signal on HTTP/1.1 client disconnect, HTTP/2 stream reset, HTTP/3 stream abort and server shutdown. Added end-to-end SSE tests for HTTP/1.1, HTTP/2 and HTTP/3.
- **HTTP/2 conformance rewrite**: `Http2Connection` now passes the h2spec suite (119 tests: 118 passed, 1 skipped, 0 failed) and `.github/workflows/h2spec.yml` is a hard gate. Fixes HPACK edge cases (strict integer/string parsing, Huffman EOS/padding validation, table-size-update ordering and max bound, malformed header blocks → COMPRESSION_ERROR), CONTINUATION interleaving and stream-state validation, SETTINGS handling, flow-control windows, content-length validation at END_STREAM, header-name/TE validation, and per-stream cancellation after RST_STREAM/GOAWAY.
- **Benchmark harness and fast paths**: new reproducible HTTP/1.1 benchmark suite under `benchmarks/` comparing Elsie with ASP.NET Core Minimal APIs, ASP.NET Core MVC, FastEndpoints, Carter and GenHTTP (raw-socket keep-alive load generator, shared wire contract, 32 connections, interleaved/rotated rounds, median of runs) with results in `benchmarks/RESULTS.md` and `docs/benchmarks.md`. Elsie hot paths were optimized (buffered request parsing, response writing, dispatcher, routing/binding, host fast path, zero-copy buffered request bodies) with no public breaking changes and no new library dependencies. New `ElsieOptions.AutomaticContentNegotiation` and `ElsieRequestIdOptions.Enabled` let apps turn off automatic `Vary: Accept` and `X-Request-Id`; the benchmark app uses both to match response-header sizes. Request-path hardening: generic 500 responses on early host failures (no dropped connections or stack traces in Production), request-body disposal on every exit path, WebSocket handler cancellation on client disconnect, and a TLS handshake timeout using `RequestHeadersTimeout`. New `tests/Elsie.Tests/FastPathRegressionTests.cs` and `tests/Elsie.Web.Tests/FastPathWireTests.cs` cover the fast paths and limits. Public API cleanup internalized `ElsieRouteListingProtocol` and `ElsieRequestDecompressionSizeExceededException`; all remaining public types have XML docs. CI/publish pack validation now includes every packable project (`Elsie.Data`, `Elsie.Data.Sqlite`, `Elsie.Extensions.OpenTelemetry`, `Elsie.Extensions.Redis`, `Elsie.Mcp` and the rest); `.github/workflows/ci.yml` and `publish-nuget.yml` pack and verify all of them.
- **One handler model (Phase 1)**: `ElsieApp.Get/Post/Put/Patch/Delete/Head/Options` and `ElsieRouteGroup.Get/...` map bound delegate handlers (and `app.Get` chains on `ElsieApp`). `ElsieModule` verbs now accept delegates too, so typed binding works in modules: `Get("/users/{id:guid}", (Guid id) => ...)`. `Group(prefix)` on a module returns a fluent `ElsieModuleGroup` (`RequireAuthorization`, `WithTags`, `WithFilter`, ...). New bindings: `[AsParameters]` (records and classes filled flat from route/query), `[FromCookie]`, `[FromForm]` (field, simple/array fields, or form POCO), `ElsieFormFile` / `IReadOnlyList<ElsieFormFile>` bound from multipart, and `ClaimsPrincipal`. New results: `ElsieResults.CreatedAt(routeName, routeValues, body)` and `ElsieResults.RedirectTo(routeName, routeValues)`. See `docs/endpoints.md`.
- **Short verbs and `Group` alias on endpoint route builders**: `app.Group("/api")` is an alias for `MapGroup` and `ElsieRouteGroup.Get/Post/...` return the group for chaining.
- **Endpoint CORS policies enforced (Phase 2)**: `RequireCors` / `Cors` metadata selects the CORS policy for actual and preflight requests (endpoint metadata, then `WithCors` item, then default). Preflight and actual responses now append the `Vary` tokens they need (`Origin`, `Access-Control-Request-Method`, `Access-Control-Request-Headers`) without replacing existing `Vary` values, and CORS headers are applied to 404, 405 and 500 responses. `ElsieMiddlewareSetup.Outer` places setup middleware outside the exception handler; CORS uses it. `ElsieResult.WithAddedHeader` appends a header value.
- **Quality pass (post-0.6.0-beta.1)**: output cache bypasses requests with `Cookie` or `Authorization` so authenticated responses are never shared (found by running the samples under concurrent load); samples, both templates (`elsie`, `elsie-api`), README and docs use the bound-handler syntax; templates target `net10.0` only and package `0.6.0-beta.1`; vulnerable transitive package pinned in the Full and Dashboard samples so `dotnet list package --vulnerable` is clean.
- **Jobs, metrics and realtime (Phase 7)**: `IElsieJobScheduler` on `ElsieBackgroundQueue` adds delayed jobs, retry policies (`ElsieJobOptions.MaxAttempts`/`RetryDelay`) and recurring jobs (`ScheduleRecurring`, `ScheduleCron` with a 5-field `ElsieCron` parser). `app.Metrics("/metrics")` serves the built-in `Elsie` meter as Prometheus text (requests by status, duration count/sum, active requests/connections, body bytes, WebSocket connections). WebSockets gain `ElsieWebSocketOptions.AllowedOrigins` (403 before the handshake for a mismatched browser `Origin`) and `SendJsonAsync`/`ReceiveJsonAsync` helpers; `ElsieServerOptions.WebSocket` exposes the limits/origin policy.
- **API versioning (Phase 6)**: `AddElsieApiVersioning(...)` resolves the request version from `X-Api-Version` (configurable), then `?api-version=`, then the default; `WithApiVersion(...)` on endpoints/groups/`ElsieModuleGroup` declares supported versions; unsupported versions return 400 problem+json with `api-supported-versions` and `Vary: X-Api-Version`; `ctx.ApiVersion()` exposes the resolved value. `ElsieApiVersion` parses `1`, `1.0`, `v1`, `v1.0`. OpenAPI host option `ApiVersion` emits a per-version document (unversioned endpoints stay included).
- **API-key auth (Phase 6)**: `AddElsieApiKeyAuth(o => o.AddKey("…", "name", scopes))` with constant-time comparison, header or query key, named keys and scopes, `RequireApiKey()` endpoint/group metadata, `RequireForAll`, `AllowAnonymous()` opt-out, 401 problem+json with `WWW-Authenticate: ApiKey`, and `ctx.ApiKeyName()` / `ctx.ApiKeyScopes()`.
- **Web links (Phase 6)**: `ElsieLink`, `ElsieLinks.Format`/`Parse` (RFC 8288) and `ElsieResult.WithLink`/`WithLinks` for `Link` headers.
- **Cookies, sessions and CSP nonce (Phase 5)**: `Set-Cookie` now enforces RFC 6265bis rules — valid token names, `SameSite=None` requires `Secure`, `__Secure-`/`__Host-` prefix rules (`__Host-` needs `Secure`, `Path=/`, no `Domain`), and request parsing unquotes DQUOTE-wrapped values. New built-in server-side sessions: `AddElsieSession(...)` + `ctx.Session()` with typed `Get/Set`, read-once flash (`SetFlash`/`GetFlash`/`PeekFlash`), `RegenerateId()` (session-fixation defense), `Abandon()`, sliding idle timeout, opaque 256-bit ids and a bounded in-memory `IElsieSessionDataStore` seam. CSP nonce support: `{nonce}` in `ElsieSecurityHeadersOptions.ContentSecurityPolicy` is replaced per request and exposed with `ElsieCspNonce.Get(ctx)`; new `ElsiePermissionsPolicy` builder for `Permissions-Policy`.
- **Files, ranges and conditional requests (Phase 4)**: `ElsieResults.File(path)` streams a disk file with a strong `ETag`, `Last-Modified`, `Accept-Ranges: bytes`, `If-None-Match`/`If-Modified-Since` → 304, single `Range` → 206 with `Content-Range`, unsatisfiable ranges → 416 (`Content-Range: bytes */length`), and `If-Range` validation (strong ETag or HTTP-date); content type is inferred from the extension and `downloadName` adds `Content-Disposition`. New `ElsieResult.WithVary(...)` appends and dedupes `Vary` tokens.
- **Output cache Vary, tags and invalidation (Phase 4)**: `WithOutputCache(...)` / `WithOutputCacheTag(...)` on endpoints, groups and `ElsieModuleGroup` configure duration, `VaryByQuery`/`VaryByHeader` variant keys and invalidation tags. Entries live in the new public `IOutputCacheStore` (default bounded `InMemoryOutputCacheStore` with a tag index); `RemoveByTagAsync`/`RemoveAsync` invalidate cached responses, and a custom store can be registered for multi-node caches.
- **Static directory index (Phase 4)**: static files serve `index.html` (configurable `IndexFiles`) for `/` and directory requests, with the normal ETag/range/cache behavior.
- **Fixed shared response-header aliasing**: `ElsieResult.Headers` no longer returns one shared mutable bag, so a 501 (or any header-less result) can no longer leak its `X-Request-Id`/`Date` into later responses under concurrency.
- **Content negotiation (Phase 3)**: `ElsieResults.Negotiate((mediaType, ctx => result), ...)` picks a representation from the `Accept` header (q-values, `type/*`, `*/*`, specificity; first offered when no `Accept`; 406 problem+json when nothing matches). Typed endpoint results are checked against `Accept` and return 406 problem+json when unrepresentable; acceptable negotiated responses add `Vary: Accept`. New `ElsieAcceptNegotiation` (`IsAcceptable`, `TrySelectBest`, `Apply`, `WithVaryAccept`).
- **RFC 9457 Problem Details (Phase 3)**: `ElsieResult.Problem` / `ctx.Problem` always write `type` (default `about:blank`) and `title` (defaults to the status reason phrase), with optional `instance`, `traceId` and new top-level `extensions` members (`ElsieResult.Problem(status, extensions: ...)` / `ctx.Problem(status, extensions: ...)`). `ValidationProblem` is RFC 9457-shaped with `type` and optional `instance`/`traceId`. Every built-in error (400/404/405/406/408/413/415/417/429/431/500/501/503) is problem+json.
- **HTTP semantics conformance (Phase 3)**: `Date` is emitted on HTTP/1.1, HTTP/2 and HTTP/3 responses (set once in `HostDispatch`); unsupported `Expect` values on HTTP/1.1 return 417 while `Expect: 100-continue` still works; unknown/unsupported methods (`TRACE`, `CONNECT`, arbitrary tokens) return 501 problem+json instead of 404/405 while known methods on a wrong path still return 405 with `Allow` (including implicit `HEAD`); oversized request headers now return 431 (was 413); header/body limit mapping is distinct. New conformance tests in `Elsie.Tests` and `Elsie.Web.Tests`.
- **Named rate-limit policies (Phase 2)**: `AddElsieRateLimiting(o => o.AddPolicy("api", p => p.TokenBucket(...)))` registers `ElsieRateLimitingMiddleware`, which enforces `RequireRateLimiting` / `RateLimit` endpoint metadata and emits `RateLimit-Limit`, `RateLimit-Remaining` and `RateLimit-Reset` (delta seconds); a limited request returns 429 problem+json with `Retry-After`. Endpoints without metadata use the default policy when one is configured. A named policy that is not registered fails loudly. Shorthands `.RateLimit(...)` and `.Cors(...)` work on route builders, route groups, `ElsieApp` and `ElsieModuleGroup`; `ElsieRateLimitingPolicy` supports fixed window, sliding window and token bucket with any `IRateLimitStore`.

### Upgrading
- **Redis setup**: `AddElsieRedis` now also registers the Redis Core app-session store (`IElsieSessionDataStore`). Register a custom app-session store after `AddElsieRedis` if you need to override it.
- **Sessions**: `ElsieAuthOptions.Cookie.SlidingExpiration = false` now stops the per-request session renewal (previously the server-side store was renewed on every authenticated request regardless). Default `true` behavior is unchanged.
- **Output cache stores**: `IOutputCacheStore` has a new default interface method `SetWithTtlAsync(...)`; existing custom stores keep working and receive TTL-aware writes through their `SetAsync` unless they override it.
- **`/metrics` is guarded in Production by default**: `app.Metrics("/metrics")` now returns **404** outside Development unless a bearer token (`BearerToken`), allow-list predicate (`AllowPredicate`), or explicit `AllowAnonymous = true` is configured. Development stays open. The endpoint also accepts an options overload `Metrics(path, configure)`.
- **Access log format changed**: `Elsie.Request` completion lines now use the route template (never the raw request path) and fields `HTTP {Method} {Route} {StatusCode} {DurationMs}ms bytes={ResponseBytes} request_id={RequestId} trace_id={TraceId} query={QueryString} headers={Headers}`; query/headers are null unless opted in. Legacy `ElsieServerOptions.LogRequests` still works alongside `RequestLog`.
- **Request id behavior**: defaults match previous releases (`X-Request-Id` accepted, `X-Correlation-Id` fallback, echoed `X-Request-Id`, alignment with parented trace ids); configure via `ElsieServerOptions.RequestId`, or disable the response header with `ElsieRequestIdOptions.Enabled = false`.
- **Cookie defaults tightened**: `ElsieCookieOptions.Secure` and `ElsieSessionOptions.Secure` now default to **true**; `ElsieAntiforgeryOptions.HttpOnly` now defaults to **true**. For plain-HTTP local development set `Secure = false` explicitly (the loopback test hosts and samples already do, or use the development environment).
- **Antiforgery is global by default**: calling `AddElsieAntiforgery()` registers a middleware gate for every mutating request. If you only want per-route `RequireAntiforgery()` middleware, set `ElsieAntiforgeryOptions.ApplyGlobally = false`.
- **Production key checks**: non-Development environments fail at startup when cookie auth has no `TicketKey` (or uses `AllowInsecureDevelopmentKey`), JWT has no signing key/authority, antiforgery has no signing key or cookie ticket key, or data protection has no durable key. Standalone `ElsieApp.Create` defaults to `Production`; use `.EnvironmentName("Development")` or `DOTNET_ENVIRONMENT=Development` locally (Generic Host uses its own `IHostEnvironment`).

## [0.5.0-beta.1] — prior

### Breaking
- Target framework is **net10.0 only** (net8.0 support dropped).
- **Antiforgery hardening:** tokens now carry an issue timestamp (`TokenLifetime`, default 2 h) and are bound to the current principal — a token minted for one user (or anonymously) no longer validates for another; `ElsieAntiforgeryOptions.Secure` now defaults to **true**; repeated `GetAndStoreToken` calls within one request return the same token and emit a single cookie.
- **Middleware pipeline (Phase D, complete):** `IElsieMiddleware` / `ElsieMiddlewareDelegate` / `ElsieMiddlewarePipeline` in Core (`Elsie.Middleware`); `ElsieApp.Use(delegate)` / `Use<T>()` (DI, per-request scope); `ElsieModule.Use(...)` module-scoped middleware (module routes only); ordering FIFO pre / LIFO post; short-circuit via `ElsieContext.Result`. Legacy `Before` / `After` / `OnError` / `MapException` hooks, `IElsieRequestFilter`, and `ConfigureElsiePipelines` are **removed** — auth gates, rate limiting, CORS, security headers, antiforgery, health, static files, and the exception handler are first-class middleware. `AddElsieMiddleware(...)` composes the app pipeline; `ElsieDispatcher` runs the pipeline only (route lookup precedes the pipeline so middleware sees route values; 405 responses carry `Allow`).
- `IRateLimitStore` gained `TryPeek(string key, out RateLimitCounters counters)` (default impl throws `NotSupportedException`) — custom stores should implement it to opt into `X-RateLimit-*` headers.
- **Cookie hardening (breaking):** `ElsieCookieAuthOptions.Secure` now defaults to **true**; `MaxAge` defaults to 8 h (emitted in `Set-Cookie`); a `CookiePrefix` is enforced at startup (`__Host-` requires `Secure`, `Path=/`, no `Domain`, and the cookie name must start with the prefix).
- `IElsiePrincipalAttacher` is now async: `Task AttachAsync(ElsieRequest, CancellationToken)` (host-side principal restore now supports sessions/JWKS lookups).

### Changed
- **Middleware (Phase D):** dispatcher runs a middleware pipeline; gate/after factories plug in directly — `Use(ElsieAuth.RequireApiKey(...))`, `Use(ElsieRateLimit.FixedWindow(...))`, `Use(ElsieSecurityHeaders.DefaultAfter())`, `Use(ElsieRateLimitHeaders.Attach(store))`, `Use(ElsieAntiforgeryService.RequireAntiforgery())`. New `ElsieCorsMiddleware` in `Elsie.Cors` (preflight 204 + ACAO on actuals; `UseElsieCors()` pipeline extension). New `docs/middleware.md`.
- OIDC: `PrincipalFromIdToken` no longer accepts unvalidated id_tokens by default (`allowUnvalidated` opt-in); optional `expectedNonce` check; state/nonce are Base64Url.
- `ElsieMetrics` meter version string bumped to `0.4.0`.

### Added
- **Background jobs**: `AddElsieBackgroundJobs()` / `.BackgroundJobs(...)` register a bounded `ElsieBackgroundQueue` (`IElsieBackgroundQueue`) plus hosted workers. Each item runs in its own DI scope, failures are counted without stopping the loop, and `EnqueueAsync` returns false when full so handlers can shed load. See `docs/background-jobs-and-localization.md`.
- **Localization**: `AddElsieLocalization()` resolves the request culture from `?culture=`, `Accept-Language` (q-values) or the default, validates against supported cultures, sets `Content-Language`/`Vary`, and adds `ctx.T("key")` with parent/default-culture fallback plus `ctx.SetCulture(...)`.
- **Hosting and tenancy middleware**: `AddElsieHttpsRedirection()` (307/308 redirects with forwarded-proto awareness, custom ports, exclusions), `AddElsieHostRouting()` (`Host` allow-list with `*.subdomain` patterns, per-endpoint `RequireHost(...)` metadata for multi-tenant listeners, 421 problem responses) and `AddElsieServerTiming()` (`Server-Timing` header with total duration plus `ElsieServerTiming.Add`/`MeasureAsync` custom metrics). See `docs/hosting-tenancy.md`.
- **Static asset polish**: precompressed `.br`/`.gz` variants served from `Accept-Encoding` (with `Vary`, per-encoding ETags and identity fallback for ranges), `Cache-Control: immutable` for content-hashed file names, and an SPA fallback (`SpaFallback`) that serves the app shell for extension-less HTML requests without masking missing assets. See `docs/static-files.md`.
- **WebSocket conformance**: `ElsieWebSocket` now assembles fragmented messages, handles interleaved control frames, rejects unmasked frames (1002), RSV bits, oversized frames/messages (1009) and invalid UTF-8 (1007), answers pings, performs a close handshake with `CloseStatus`/`CloseStatusDescription`, serializes concurrent sends, exposes byte counters, and negotiates subprotocols (`ElsieResult.WebSocket(handler, "chat.v1")` → `socket.Subprotocol`). Limits and switches live on `ElsieWebSocketOptions`.
- **Realtime rooms** (`Elsie.Realtime`): `ElsieWebSocketHub` / `ElsieWebSocketGroup` for named rooms, parallel broadcast with dead-connection cleanup, `Join` leases and `BroadcastAllAsync`.
- **SSE polish**: `ElsieSseEvent` record, spec-ordered event writing, `WriteRetryAsync`, `WriteHeartbeatAsync`, resumable `ElsieSse.GetLastEventId(...)` and `AcceptsEventStream(...)`. See `docs/realtime.md`.
- **Data protection** (`Elsie.Security`): `AddElsieDataProtection()` → `IElsieDataProtector`, AES-256-GCM with a versioned, purpose-bound key ring (`ForPurpose`, authenticated envelopes, tamper/foreign-key detection returning false). Keys come from a shared `MasterKey`, a persisted `KeyFilePath` ring with automatic `KeyLifetime` rotation (retired keys still decrypt), or an ephemeral process key for tests (`IsEphemeral`). See `docs/security.md`.
- **Security headers middleware**: `AddElsieSecurityHeaders(...)` → `ElsieSecurityHeadersMiddleware` with configurable `X-Content-Type-Options`, `X-Frame-Options`, `Referrer-Policy`, `Permissions-Policy`, CSP/COOP/CORP/COEP, HTTPS-only `Strict-Transport-Security` (+`HstsPreload`) and optional `Cache-Control: no-store` on errors.
- **Endpoint authorization enforcement**: `AddElsieEndpointAuthorization()` applies `RequireAuthorization(...)` / `AllowAnonymous()` metadata mapped on endpoints and groups (challenge/forbid via the configured cookie/JWT scheme, named policies from `AddElsiePolicy`).
- **Endpoint (minimal-API) model**: `app.MapGet/MapPost/MapPut/MapPatch/MapDelete/MapHead/MapOptions/MapMethods` and nested `MapGroup` on the host, route groups, or a standalone `ElsieEndpointRegistry` (`services.AddElsieEndpoints(...)` for custom hosts and tests). Delegate parameters bind from route, query, header, JSON/form body, or DI (`[FromRoute]`, `[FromQuery]`, `[FromHeader]`, `[FromBody]`, `[FromServices]`); POCO/record bodies run registered `IElsieValidator<T>` automatically. Return values may be `ElsieResult`, `IElsieResult` (new `ElsieResults` factory, app JSON options), strings, POCOs, or tasks/value-tasks of those. Endpoint filters (`IElsieEndpointFilter`, `AddEndpointFilter`/`WithFilter`) run around handlers, and endpoint metadata (`RouteDescriptor.Metadata`, `ElsieContext.Endpoint`) carries authorization/CORS/rate-limit requirements for middleware. Mapping infers OpenAPI request/response schemas from the delegate. Module routes and mapped endpoints share one `RouteTable`. See `docs/endpoints.md`.
- **Inbound request body decompression**: `AddRequestDecompression` / `ElsieApp.UseRequestDecompression()` decode `Content-Encoding: gzip` / `deflate` / `br` request bodies (stacked codings decoded in reverse application order) so `BindJsonAsync` / form / multipart binding sees plain bytes; unsupported codings → 415, decompressed body over `ElsieRequestDecompressionOptions.MaxDecompressedBodySize` (default 10 MiB) → 413 mid-stream (no full-body buffering); requests without `Content-Encoding` pass through untouched; operates at Core/context level so it applies to HTTP/1.1, HTTP/2, and HTTP/3
- **Response caching helpers for dynamic routes**: `ElsieResult.WithCacheControl(...)` (fluent `ElsieCacheControl` — public/private/max-age/s-maxage/no-store/no-cache/must-revalidate/immutable), `WithETag(etag, weak)` / `WithComputedETag()` (strong SHA-256) / `WithLastModified(...)`, and RFC 9110 §13 conditional evaluation (`EvaluateConditional` / `ElsieCaching.ConditionalGet()` middleware) with spec precedence (If-Match > If-Unmodified-Since > If-None-Match > If-Modified-Since), weak/strong comparison rules, 304 (no body, no stale Content-Length, validators preserved) and 412 mapping
- **Streaming response compression**: `BodyWriter` (streaming) responses now negotiate Brotli/GZip like buffered bodies — per-chunk incremental compression, Content-Length stripped (HTTP/1.1 sends chunked), `Vary: Accept-Encoding`; SSE (`text/event-stream`) intentionally excluded to preserve per-event flush delivery; never double-compresses app-encoded payloads
- **Hot reload (IOptionsMonitor)**: `Elsie:Server` binds onto `ElsieServerOptions` and `Elsie:Cors` binds onto CORS policies; config reloads flow into the live instances so server limits/timeouts, compression, `LogRequests`, and CORS origins/methods/headers update without restart (safe-knob list documented in `docs/hosting-and-aot.md`; routing/modules/binding/listener settings stay restart-only)
- **OpenAPI 3.1** (`openapi: 3.1.0`, JSON Schema 2020-12): nullable properties and optional query parameters are emitted as type unions (`["string", "null"]`) instead of the removed `nullable` keyword
- **Offline Scalar UI**: bundled `@scalar/api-reference` standalone bundle (embedded resource, served at `{UiPath}/standalone.js`) when `UseScalarCdn = false`; update via `tools/UpdateScalarAssets.sh`
- **JWKS signing-key discovery** (`JwksResolver`): OIDC `/.well-known/openid-configuration` or explicit `JwksUrl` discovery via `ConfigurationManager`, refresh on `ElsieJwtBearerOptions.JwksRefreshInterval` (default 24 h), `kid` validation with rollover (previous keys kept), unreachable authority → clean 401 (never crashes); `AllowHttpMetadata` knob for dev/test
- **Server-side sessions (A2):** `IElsieSessionStore` + bounded `InMemoryElsieSessionStore` (~100k entries, sliding TTL, `TimeProvider`, LRU eviction); cookie v2 opaque ≥128-bit session ids; `SignInAsync` stores server-side when a store is configured; `SignOutAsync` removes the entry; principal restored per request with sliding renewal
- **Challenge/Forbid (A4):** `ElsieAuthResultExtensions.Challenge(ElsieContext)` (JWT → 401 + `WWW-Authenticate: Bearer`; cookie → 302 `ChallengeLoginPath`) and `Forbid(ElsieContext)` (302 `ForbidAccessDeniedPath` or 403); auth gates use them when configured
- **Named authorization policies (A5):** `ElsieAuthorizationPolicy` (requirement predicates + `RequireRole`/`RequireClaim` shortcuts), `AddElsiePolicy(...)` registry extension, `ElsieAuthGates.RequirePolicy(name)` with startup validation of unknown policy names
- **Redis distributed rate limiting** — new package `Elsie.Extensions.RateLimiting.Redis`: `RedisFixedWindowStore` / `RedisSlidingWindowStore` / `RedisTokenBucketStore` (atomic Lua scripts), `RedisRateLimit.FixedWindow/SlidingWindow/TokenBucket` factories (shared multiplexer or connection-string), `RedisRateLimitOptions` (key prefix `elsie:rl:`, ~100 ms op timeout, fail-open default / optional fail-closed outage policy)
- `RateLimitCounters` + `IRateLimitStore.TryPeek` and `ElsieRateLimitHeaders.Attach(store)` after-hook emitting `X-RateLimit-Limit` / `X-RateLimit-Remaining` / `X-RateLimit-Reset`
- `Microsoft.Extensions.Logging.Abstractions` / `DependencyInjection.Abstractions` / `DependencyInjection` pins bumped to 10.0.5 (StackExchange.Redis 3.1.0 requires Logging.Abstractions ≥ 10.0.5)
- Generic Host integration: `HostApplicationBuilder.UseElsie`, `AddElsieApp`, `ElsieApp.HostedService<T>`, config `Elsie:Urls` / `Elsie` section bind
- Structured request logging (`Elsie.Request`), W3C `traceparent` propagation, expanded `ElsieMetrics` (duration histogram, active requests, body sizes, websockets)
- `ElsieOptions.ShowExceptionDetails` (dev HTML exception page; auto-on in Generic Host Development)
- OIDC PKCE helpers (`CreateCodeVerifier` / `CreateCodeChallenge`) + `code_challenge` / `code_verifier` on authorize/token exchange.
- Streaming HTTP/1.1 request bodies (`Content-Length` + `Transfer-Encoding: chunked`) with keep-alive drain; unknown-length response `BodyWriter` uses chunked TE; static files stream with `Content-Length` (no double-buffer)
- `ElsieRequestException` (protocol 4xx mapped by dispatcher — body idle timeout → 408)
- Multipart file spill: `ElsieOptions.MultipartMemoryThresholdBytes` (default 1 MiB); large `ElsieFormFile` parts use temp files + `IAsyncDisposable`
- HTTP/2 protocol hardening (PING/SETTINGS/WINDOW_UPDATE/pseudo-headers/flow control) + Linux `h2spec` workflow (`tools/Elsie.H2SpecHost`)
- TCP keepalive on accept (`TcpKeepAlive` / `TcpKeepAliveTime` / `TcpKeepAliveInterval`) + `ConnectionIdleTimeout` for keep-alive gaps
- Unix domain sockets: `http+unix:///path`, `http://unix:/path`, `ElsieListenOptions.FromUnixSocketPath` (HTTP/1.1)
- **C4 quality gates**: `.editorconfig` + `dotnet format Elsie.sln --verify-no-changes` CI step; **nightly workflow** (`.github/workflows/nightly.yml`, cron + manual dispatch) with a 10-min black-box parser fuzz (`tests/Elsie.Fuzz`, standalone — raw-socket HTTP/1.1 + HTTP/2 frames/HPACK, no crashes/hangs/5xx-internal, bounded working set) and a 30-min soak/load smoke (route + dispatch + static streaming over h1/h2); native-AOT smoke tool `tools/Elsie.AotSmoke` (publish `PublishAot=true` + run trimmed binary) with `DynamicallyAccessedMembers` annotations in `ElsieServiceCollectionExtensions`

- **HTTP/3 (Phase E):** `ElsieListenOptions.EnableHttp3` starts a UDP `QuicListener` (TLS + ALPN `h3`, guarded by `QuicListener.IsSupported`); `Http3Connection` serves requests through the same pipeline as HTTP/1.1/2; clean-room **QPACK** codec (RFC 9204: static table, literals, Huffman) + HTTP/3 framing (RFC 9114) + control streams (SETTINGS/GOAWAY/MAX_PUSH_ID); lazy DATA-frame request bodies (bounded by `MaxRequestBodyBytes`); response trailers on h3. Verified by unit tests + `http3.yml` interop (`curl --http3` + aioquic). WebTransport explicitly out of scope.
- **HTTP/2 response trailers (E1):** `ElsieResponse.AddTrailer(name, value)` → trailing HEADERS frame (h2 + h3) — the gRPC status channel.
- **`Elsie.Extensions.Auth.Redis` (B2):** `RedisSessionStore : IElsieSessionStore` (StackExchange.Redis, `elsie:session:` prefix, sliding TTL, per-op timeout) + Testcontainers integration tests.
- **Fuzz throughput:** `tests/Elsie.Fuzz` batches inputs per keep-alive/TLS connection with tight read budgets and runs 8 concurrent workers (~30 inputs/s locally).
- **Full QPACK (RFC 9204, E2):** HTTP/3 now uses real dynamic tables — decoder with encoder-instruction parsing (Insert With/Without Name Reference, Duplicate, Set Dynamic Table Capacity), static+dynamic references incl. post-base indexing, Required Insert Count reconstruction, and blocked-stream delivery; encoder inserts repeated response fields up to the peer's advertised capacity and emits encoder-stream instructions plus the required decoder instructions (Section Acknowledgment / Insert Count Increment / Stream Cancellation). `ElsieServerOptions.QpackMaxTableCapacity` (default 4096) and `QpackBlockedStreams` (default 100) configure the advertised SETTINGS; capacity-0 interop remains. RFC 9204 Appendix B test vectors.
- **WebSocket over HTTP/3 (RFC 9220, E3):** extended CONNECT (`:protocol: websocket`) upgrades the request stream into a WebSocket tunnel (`SETTINGS_ENABLE_CONNECT_PROTOCOL=1`); unknown `:protocol` → 501. Sample `Elsie.Sample.Http3` gained a `CONNECT /ws` echo route.
- **gRPC (Phase F):** new package **`Elsie.Grpc`** — `ElsieServiceBinder` (`Grpc.Core.ServiceBinderBase`, all 4 `AddMethod` families), `ElsieServerCallContext` (deadline → `RequestAborted`, metadata, cancellation, status), 5-byte framing, `grpc-status`/`grpc-message` trailers over h2 + h3, `application/grpc` gate (415), gRPC↔HTTP status mapping, deadline → `DEADLINE_EXCEEDED`, reflection-lite (`grpc.reflection.v1alpha`), `ElsieApp.MapGrpcService<T>()`. HTTP/2 first + HTTP/3 when the h3 listener is active. Sample `Elsie.Sample.Grpc` (Greeter, unary + streaming), `docs/grpc.md`, CI `grpc.yml` (grpcurl list/call/stream).
- **h2/h3 response streaming:** `BodyWriter` responses (SSE, static files, gRPC) stream as DATA frames instead of being buffered; trailers are re-read after the body writer completes so `grpc-status` is emitted correctly.

### Fixed
- HTTP/1.1 requests with a missing or duplicate `Host` header are rejected with 400 (RFC 7230 §5.4; absolute-form request-targets exempt, HTTP/1.0 unaffected)
- A second HTTP/3 client control stream now closes the connection instead of being tolerated (RFC 9114 §6.2.1; initially `H3_ID_ERROR` 0x108, corrected to `H3_STREAM_CREATION_ERROR` 0x103 in 0.4.1-beta.1)
- Response-header CRLF injection attempts now surface as 400 (`ElsieHeaderValidationException`) instead of 500; injection remains blocked
- `DisconnectWatcher` no longer aborts in-flight requests on a graceful TCP half-close (FIN): only genuine socket errors (RST/dispose) cancel `RequestAborted`, so half-closed clients still receive their response
- `ElsieServer` start/stop no longer uses sync-over-async (`.GetAwaiter().GetResult()` on QUIC listener start/dispose) — async all the way, public API unchanged
- 204/304 responses no longer carry a synthesized `Content-Length: 0` on HTTP/1.1 (RFC 9110 §8.6)
- `DisconnectWatcher` no longer wedges keep-alive connections: the blocking `Socket.Receive(Peek)` raced the handler's own body reads (bytes drained between `Poll` and `Receive` blocked forever; `Dispose()` then waited on the stuck loop), permanently hanging HTTP/1.1 connections under body churn — now a non-blocking `Available` probe (soak-found, regression-tested with 400-iteration keep-alive POST churn)
- HTTP/3 peer `SETTINGS` parsing no longer infinite-loops: `QuicVarInt.Read` return value (the parsed integer) was added to the cursor instead of the consumed byte count, spinning forever on any setting whose value is 0 (e.g. a legal `SETTINGS_QPACK_MAX_TABLE_CAPACITY=0`) and starving the connection's encoder lock (soak-found)
- Latent `ResponseCompression` bug: a BodyWriter-only response could be mis-shaped as a zero-length buffered body (null `byte[]` → empty `ReadOnlyMemory<byte>`), losing the streamed body
- HTTP/3 request-body byte-order corruption: `QuicRequestBodyStream` no longer pushes the unconsumed remainder of a split DATA frame back onto the channel (frames are served strictly in wire order; the old push-back reordered bytes behind later frames and, via the channel's SingleWriter contract, dropped data). Any frame larger than the consumer's read buffer (CopyToAsync 81920-byte reads, gRPC 5-byte header reads) used to trigger it.
- HTTP/3 QPACK violations now terminate the connection with the RFC 9114 §8.1 error codes (`H3_QPACK_DECOMPRESSION_FAILED` 0x200, `H3_QPACK_ENCODER_STREAM_ERROR` 0x201, `H3_QPACK_DECODER_STREAM_ERROR` 0x202) instead of being swallowed (a poisoned decoder buffer failed every later stream).
- QPACK decoder no longer overflows the `int` accumulator on long integer continuation runs (fuzz-found; now raises `QpackException` instead of `ArgumentOutOfRangeException`).
- gRPC `grpc-timeout` values are validated against the spec's 1–8 digit span; a client-sendable 17-digit value no longer throws `OverflowException` (500) — the deadline is ignored.
- Deleted the hook-era `ElsieBeforeDelegate` named delegate type and dead members (`ElsieMiddlewarePipeline.Count` is internal, `ElsieServerCallContext.FullMethodName`/`PeerName`, `ElsieGrpcOptions.WriteResponseHeaders`); `RequireAntiforgery()` returns an `IElsieMiddleware`.
- HTTP/3 QPACK conformance: literal-name Huffman flag at bit 4 (not bit 7), post-base `0001`/`0000` vs `001` prefixes, correct QPACK static table (RFC 9204 Appendix A, 99 entries).
- HTTP/3 per-stream body state (removed the shared `BodyStream` 413 race) and `QuicVarInt.Read` returns a protocol-error sentinel (no `OverflowException`) for >2 GiB frame lengths; frame reader caps payload sizes.
- README documents the middleware model and the **NO-KESTREL** constraint; stale `MapException` / `ConfigureElsiePipelines` / `Before(...)` examples removed.
- Response writer no longer buffers `BodyWriter` when `Content-Length` is already set (static files / known-length streams)
- HTTP/1.1 smuggling defenses: reject CL+TE, differing duplicate Content-Length, non-`chunked` Transfer-Encoding; cap chunk-size/line length
- `Expect: 100-continue` interim response (disable via `ElsieServerOptions.DisableContinue`)
- Canonicalize request paths at host boundary (`//`, `.`/`..`; reject root escape / `\\` / NUL)
- Client disconnect cancels `RequestAborted` (toggle `AbortRequestsOnClientDisconnect`)
- Emit RFC 7231 `Date` response header; empty body for 204/304; compression respects `q=` and always sets `Vary: Accept-Encoding`
- Enforce `RequestBodyIdleTimeout` on body reads (408)
- Shutdown force-closes drained connections (`ShutdownAbortConnections`)
- Static files: path containment uses directory boundary (blocks sibling root-prefix escapes)
- Reject CR/LF/NUL in response header names/values, cookie Path/Domain, and file download names
- Ignore unsafe client `X-Request-Id` / `X-Correlation-Id` when echoing `X-Request-Id`
- Route matching: invalid percent-encoding no longer throws

## [0.4.1-beta.1] — prior

### Added
- **Per-request deadline middleware**: `ElsieApp.UseRequestDeadline(TimeSpan)` / `AddRequestDeadline` aborts a handler that exceeds the span with `408 Request Timeout` (when the response has not been started); the deadline is linked into the handler's dispatch cancellation token; WebSocket / streaming (SSE) responses are exempt
- **Connection governance**: TCP connections over `MaxConcurrentConnections` now get a graceful `503` (was a silent dispose); HTTP/3 connections are bounded by the same slot and refused when over the limit; new opt-in `MaxConnectionsPerIp` (default 0 = off, NAT risk documented); new `KeepAliveMaxRequests` (default 1000) closes an HTTP/1.1 keep-alive connection with `Connection: close` after the configured number of requests
- **103 Early Hints (RFC 9118)**: `ctx.SendEarlyHints(params string[] links)` emits `103` with `Link` headers before the final response on HTTP/1.1, HTTP/2, and HTTP/3; repeatable, no-op after the response has started / on upgrade
- **In-memory output cache**: `ElsieApp.UseOutputCaching()` / `AddOutputCaching` (LRU, default 1024 entries / 64 MiB) caches successful GET/HEAD responses keyed by method + route + query + `Accept-Encoding`; honors `Cache-Control: no-store`/`no-cache`; composes with `WithETag` → `304` on `If-None-Match` match
- **Pure-codec fuzz targets** (QPACK encoder round-trip + HTTP/3 frame parser) wired into the nightly `Elsie.Fuzz` batch; new warn-only `benchmarks.yml` workflow (never blocks CI)

### Fixed
- **Output cache**: responses carrying `Set-Cookie` are never cached — a shared cache would otherwise replay one client's cookie to another (cross-user session leak)
- **HTTP/3**: unknown/extension control-stream frame types are ignored per RFC 9114 §9 (not aborted); a duplicate client control stream now closes with `H3_STREAM_CREATION_ERROR` (`0x103`, was `0x108`)
- **HTTP/1.1**: an empty or whitespace-only `Host` header is rejected with `400` (RFC 7230 §5.4)
- **HTTP/2**: `:authority` is required for all requests except CONNECT and `OPTIONS *` (RFC 9113 §8.3.1); a missing `:authority` is a stream-level `PROTOCOL_ERROR`
- **DisconnectWatcher**: a graceful FIN followed by a RST now fires `RequestAborted` (previously stopped at FIN)
- **HTTP/3 drain**: connection shutdown is bounded by `ConnectionDrainTimeout` (was a hardcoded 5s) so an in-flight stream cannot hold shutdown open
- **HTTP/3 frame parser**: a negative length varint (value > `int.MaxValue`) is treated as a truncated frame (`InvalidOperationException`) instead of throwing `ArgumentOutOfRangeException` (found by fuzz)

### Documented
- `ElsieRequest.ContentLength` keeps reporting the wire (compressed) size after request-body decompression (streaming decode, never buffered) — pinned by a test; see `docs/production.md`
- New `docs/production.md` (deadline / governance / caching / compression / decompression matrix); `docs/middleware.md` documents the new middleware

## [0.3.0-beta.2] — 2026-07-31

### Breaking
- Package **Elsie** is now the HTTP host (was a metapackage over `Elsie.Web`).
- Package **Elsie.Web** removed — use **Elsie** (same assembly `Elsie.Web.dll` / namespaces).
- Project paths: `src/Elsie.Core` (kernel), `src/Elsie` (host). `src/Elsie.Meta` deleted.
- Rate limit **default partition** no longer reads `X-Forwarded-For` (use `ForwardedPartitionKey`).
- Cookie auth `SameSite` is now `ElsieSameSite` (removed Auth-local `SameSiteMode`).

### Migration
- Apps: keep `PackageReference Include="Elsie"` (recommended).
- If you referenced **Elsie.Web** explicitly, switch to **Elsie**.
- Monorepo `ProjectReference` consumers: point host at `src/Elsie/Elsie.csproj`, core at `src/Elsie.Core/Elsie.Core.csproj`.
- Rate limit behind proxies: pass `partitionKey: ElsieRateLimit.ForwardedPartitionKey` when XFF is trusted.

### Added
- Connection caps, drain shutdown, header timeouts, listen backlog
- Request `TraceIdentifier` + `X-Request-Id`; `ActivitySource("Elsie")`; `Meter("Elsie")`
- Optional `ILoggerFactory` via `ElsieApp.Logging`
- Response compression (`.Compression()`)
- Static files: streaming, ETag, If-Modified-Since, Range
- Multipart file uploads (`ElsieFormFile`, `ReadFormAsync`)
- `IRateLimitStore`; `ElsieRateLimit.TokenBucket`; security headers helper
- Dependabot (NuGet + GitHub Actions)
- Antiforgery (header **or** form field) + minimal OIDC helpers (`Elsie.Auth`)
- Request body buffer shared across bind/antiforgery reads
- `Elsie.Validation` DataAnnotations package
- OpenAPI prebuilt document + embedded UI mode; `WriteToFileAsync`; `WithExample`
- Absolute `UrlFor(..., absolute: true)`; Problem `type` URI
- Samples: Dashboard CSRF/validation; Full/Api compression, headers, validation, logging
- Docs: architecture, lifecycle, production checklist, anti-patterns, minimal APIs migration
- CI: vulnerable package scan, coverage collect, Validation pack

### Non-breaking
- Namespaces `Elsie` / `Elsie.Web` unchanged.
- Assembly names `Elsie.dll` (core) and `Elsie.Web.dll` (host) unchanged.
- Docs/README/templates aligned with host package id **Elsie**, CSRF, token bucket, validation, production samples.
- Samples use NuGet `PackageReference` (pinned `0.3.0-beta.2`) — no `src/` project refs; copy a sample folder and `dotnet run`.

## [0.3.0-beta.1] — 2026-07-31

### Added
- **`ElsieApp`** fluent host — TCP HTTP/1.1, TLS, opt-in HTTP/2, WebSockets, static files, OpenAPI
- `.Server(...)` limits + **`UseForwardedHeaders`** (`X-Forwarded-For` / `Proto` / `Host`)
- **413 Payload Too Large** when request body exceeds `MaxRequestBodyBytes`
- Multipart form field binding; native cookie AES-GCM tickets + JWT validation
- CORS preflight filter; loopback `ElsieTestHost`
- Expanded security suite (tickets, traversal, limits, forwarded headers, H1 parser)
- Sample **Dashboard** multi-page Fluid + cookie auth
- CI/publish: version from `Directory.Build.props`; metapackage dependency validation

### Changed
- **Elsie.Web** is self-contained (MS.DI only) — no ASP.NET shared framework
- Host entrypoint: `ElsieApp` / `ElsieWeb.Run`
- Cookie auth requires explicit `TicketKey` (or `AllowInsecureDevelopmentKey` for local only)
- Ticket secrets must be ≥ 16 characters when using `TicketKeyFromString`
- Package layout: HealthChecks + RateLimiting in **Elsie.Core**
- Default `ExceptionHandler` omits exception detail

### Security
- Constant-time compare for API-key / header gates
- Cookie tickets AES-GCM; reject missing production ticket keys
- Path-traversal checks on static files; body size caps (H1 + H2)
- Forwarded headers off by default (enable only behind trusted proxies)

### Removed
- `WebApplication` / `MapElsie` / `UseElsie` / `MapElsieOpenApi` / `TryGetHttpContext` host APIs
- ASP.NET Authentication / TestServer dependencies from Auth, Cors, Testing
- Package IDs: **Elsie.AspNetCore** (historical), **Elsie.HealthChecks**, **Elsie.RateLimiting**, **Elsie.FluentValidation**
- `ctx.Negotiate`, legacy typed route/query helpers, `ReadJsonAsync`
- `ElsieResult.NotAcceptable` (was only used by Negotiate)
- `RouteTable.TryMatch` (use `Lookup`)
- Dead `ElsieOptionsSetup` registration

### Fixed
- `ElsieResult.Problem` is the single problem+json builder (`instance` / `traceId` optional); `ctx.Problem` delegates to it

## [0.2.0-alpha.2] — 2026-07-30

### Changed

- **`Elsie`** is now an app-facing **meta-package** (`dotnet add package Elsie` → `Elsie.Web` → `Elsie.Core`)
- Host-agnostic assemblies publish as **`Elsie.Core`** (was package id `Elsie` in `0.2.0-alpha.1`)
- Templates reference package `Elsie` instead of `Elsie.Web`
- README rewritten for a shorter quickstart and clearer package layout

## [0.2.0-alpha.1] — 2026-07-30

### Added

- Multi-targeting **`net8.0;net10.0`** with Central Package Management
- Routing precedence (static > constrained > param > catch-all), optional params/defaults, richer constraints, ambiguity/name validation, `RouteBuilder` metadata, `ctx.UrlFor`
- Request model: Scheme/Host/PathBase/Protocol/RemoteIp, multi-value headers, cookies
- Results: Html, File, Created, Accepted, 307/308, NotModified, SSE, header/cookie fluent helpers
- Binding: typed `Route`/`Query`/`Require*`, `BindQuery`/`BindRoute`/`BindFormAsync`, JSON body size guard
- Pipelines: transformable after-hooks; `MapException` + module `OnError` chain
- Host: `ElsieWeb.RunAsync` / non-generic run, terminal `MapElsie`, static files, OpenAPI + optional Scalar UI page
- **`Elsie.Views`** rebuilt on Fluid (Liquid)
- **`Elsie.Auth`** — cookie/JWT, `RequireAuthenticated` / Role / Claim / Policy, sign-in helpers
- **`Elsie.Cors`** — Elsie-native preflight + ACAO after-hook
- **`Elsie.HealthChecks`** — `/healthz`, live, ready
- **`Elsie.RateLimiting`** — fixed/sliding window before-hooks
- **`Elsie.Templates`** — `dotnet new elsie` / `elsie-api`
- Sample **`Elsie.Sample.Full`** kitchen sink
- Committed guides under `docs/`

### Changed

- `ElsieOptions` registration composed safely; removed detached options bug
- `ElsieJson.DefaultOptions` is an immutable fallback (no static `Configure` mutation)
- Modules remain singletons; test hosts scope per request with `ValidateScopes`
- `ElsieAuth.RequireApiKey` defaults to **all methods** (`onlyMutatingMethods: false`)
- Single response bake path: `ElsieHttpResponse.FromDispatch`

### Fixed

- OpenAPI `Produces<object>()` free-form schema lookup
- Dispatcher cancellation-token linking
- Scoped DI capture in in-memory / test hosts

## [0.1.0-alpha.1] — prior

Initial alpha surface (modules, routing, results, ASP.NET host, testing, FluentValidation, early views/OpenAPI). Superseded by 0.2.0-alpha.1.
