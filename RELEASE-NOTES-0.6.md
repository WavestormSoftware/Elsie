# Elsie 0.6.0-beta.1

Elsie 0.6.0-beta.1 is a prerelease of the Elsie web framework for .NET 10.

## What is in this release

- One handler model: bound delegates on `ElsieApp`, route groups and modules, typed binding, `[AsParameters]`, `[FromCookie]`, `[FromForm]`, form files, `ClaimsPrincipal`, named routes and redirects.
- Endpoint policies enforced in the pipeline: authorization, CORS, named rate limiting, API keys, versioning, request decompression and response caching.
- HTTP conformance: RFC 9457 Problem Details everywhere including 500s, content negotiation, `Date`/chunked/`Expect`/417/431/501 handling, h2spec-clean HTTP/2, HTTP/3 with QPACK, WebSocket over HTTP/3, gRPC and server-sent events.
- Security defaults: secure cookies, global antiforgery, production key checks, CSP nonces, HSTS helper, `/metrics` guarded in Production, no stack traces in Production, redacted request logs.
- Data, caching, sessions and background jobs: `Elsie.Data` with SQLite migrations, app/output cache, Redis app sessions, bounded job queue with cron, signed/encrypted cookies, password hashing, validation and OpenTelemetry.
- Developer experience: `Elsie.Cli` `elsie new` templates, rich Development error page, linear guide in `docs/guide/`, generated API docs, MCP coding-agent tools and `AGENTS.md` / `CLAUDE.md`.
- Performance and benchmarks: reproducible HTTP/1.1 benchmark suite with fair response headers and host-load capture; Elsie hot paths optimized with no new runtime dependencies.
- New optional switches: `ElsieOptions.AutomaticContentNegotiation` and `ElsieRequestIdOptions.Enabled`.

## Known limits

- Prerelease: APIs may still change; the package version is `0.6.0-beta.1`.
- .NET 10 only; net8.0 is not supported.
- Standalone `ElsieApp.Create` defaults to Production and fails at startup without required auth/antiforgery/data-protection keys; set `DOTNET_ENVIRONMENT=Development` or `.EnvironmentName("Development")` locally.
- `/metrics` in Production requires a bearer token, predicate or `AllowAnonymous = true`; Development is open by default.
- Benchmarks run on a shared 2-vCPU VM; treat small RPS gaps as noise and check the host load stated in `benchmarks/RESULTS.md`.
- This release notes file does not publish packages to NuGet; CI runs Linux and Windows.
