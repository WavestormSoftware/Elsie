# Elsie HTTP/1.1 benchmark results

Measured on **2026-12-16** (UTC) with the repo harness in `benchmarks/`. The raw, machine-readable
session is in [`benchmarks/results.json`](results.json). All 42 framework/case cells verified: status,
byte-for-byte body, canonical body equality across frameworks, and the custom header/cookie contract
passed with zero errors.

Method, case definitions, and reproduce steps are in [docs/benchmarks.md](../docs/benchmarks.md).
These are **honest, unnormalized defaults**: framework response headers differ, and this run took place
on a shared, noisy 2-vCPU VM. Read the limitations before using the numbers.

## Environment

| Item | Value |
|---|---|
| Machine | `vby3c4f45l` (AMD Ryzen 7 3800X virtualized, 2 logical CPUs) |
| OS / arch | Ubuntu 24.04.5 LTS · X64 |
| Memory | 3.8 GiB |
| .NET runtime | 10.0.15, commit `8e0f8ed2312954727f8919d7d1c2f78b483b4ee7` |
| .NET SDK | 10.0.404 |
| ASP.NET Core shared framework | 10.0.15 (Minimal APIs and MVC apps) |
| Elsie | source in this repository (no third-party runtime dependencies) |
| FastEndpoints | 9.0.0 (`FastEndpoints`, `FastEndpoints.Generator`; FluentValidation 12.2.0 resolved) |
| Carter | 10.0.0 (FluentValidation 12.1.0 resolved) |
| GenHTTP | `GenHTTP.Full` 11.3.0; `Microsoft.Bcl.Cryptography` 10.0.16 |
| GC / environment | Release builds, Production, workstation concurrent GC (`DOTNET_gcServer=0`, `DOTNET_gcConcurrent=1`) |
| Logging / Elsie observability | logging off; Elsie startup banner, access log, request log, metrics and tracing disabled; keep-alive cap unlimited |

Comparison package versions are resolved at run time by NuGet from each app's package references during
restore/build. The versions above were observed in the restored `project.assets.json` files for this run.
Elsie library projects have no third-party runtime dependencies; benchmark apps are only for measurement.

## Exact command

```bash
bash benchmarks/run.sh --framework all --case all \
  --connections 32 --warmup 1 --duration 2 --runs 3 \
  --output benchmarks/results.json
```

Config recorded in the JSON: **32 persistent HTTP/1.1 keep-alive connections**, 1 s warmup, 2 s measured
run, 3 runs per framework/case, median reported, one server process at a time. The server is restarted
between every measurement round and case. Rounds are interleaved across frameworks and each framework's
position is rotated every round so host-load drift and position bias do not always hit the same server.
The load generator is the repo's raw-socket client; every response is validated per request (not only in
the probe).

To reproduce with the harness defaults instead, run `bash benchmarks/run.sh` (no arguments: 32
connections, 2 s warmup, 5 s measurement, 3 runs). Use the exact command above to reproduce this session's
settings.

## Requests per second (median of 3 runs)

| Case | Elsie | ASP.NET Core Minimal APIs | ASP.NET Core MVC | FastEndpoints | Carter | GenHTTP | Best | Elsie % of best |
|---|---:|---:|---:|---:|---:|---:|---|---:|
| `plaintext` | 73,127 | 61,992 | 37,916 | 69,397 | 63,170 | 63,839 | Elsie | 100.0% |
| `json` | 68,568 | 65,683 | 37,554 | 48,579 | 74,450 | 43,580 | Carter | 92.1% |
| `param` | 77,829 | 78,703 | 21,484 | 67,737 | 63,862 | 61,836 | ASP.NET Core Minimal APIs | 98.9% |
| `query` | 56,454 | 43,328 | 14,469 | 26,340 | 41,154 | 39,100 | Elsie | 100.0% |
| `post-json` | 32,229 | 31,813 | 15,595 | 24,536 | 28,205 | 24,015 | Elsie | 100.0% |
| `header-cookie` | 64,523 | 54,789 | 27,825 | 45,358 | 47,719 | 53,992 | Elsie | 100.0% |
| `json-list` | 37,254 | 30,901 | 25,879 | 33,146 | 48,031 | 31,402 | Carter | 77.6% |

## p99 latency (ms, median of 3 runs)

| Case | Elsie | ASP.NET Core Minimal APIs | ASP.NET Core MVC | FastEndpoints | Carter | GenHTTP |
|---|---:|---:|---:|---:|---:|---:|
| `plaintext` | 1.884 | 1.453 | 2.322 | 1.411 | 1.713 | 2.397 |
| `json` | 2.200 | 2.101 | 3.358 | 1.933 | 1.324 | 3.383 |
| `param` | 1.511 | 1.458 | 4.109 | 1.564 | 1.860 | 2.185 |
| `query` | 2.349 | 3.179 | 5.994 | 4.351 | 2.976 | 4.048 |
| `post-json` | 3.466 | 2.860 | 5.228 | 3.805 | 3.474 | 5.021 |
| `header-cookie` | 2.335 | 2.423 | 3.746 | 2.705 | 2.978 | 2.616 |
| `json-list` | 3.980 | 4.481 | 3.927 | 3.298 | 2.613 | 5.310 |

## Honest summary / limitations

- **Elsie was fastest in 4 of 7 cases** (`plaintext`, `query`, `post-json`, `header-cookie`), within
  1.1% of best on `param` (Minimal APIs), 7.9% behind Carter on `json`, and 22.4% behind Carter on
  `json-list` in this session.
- **The shared VM was very noisy.** Host load average was roughly 6–8 on 2 logical CPUs during this
  session, and per-run RPS varied by up to 3× on the same case/framework (see the raw per-run values in
  `benchmarks/results.json`; for example `json-list` Elsie runs were 37,254 / 31,403 / 58,596, and Carter
  runs were 48,031 / 24,827 / 70,208). The large `json-list` and `json` gaps are therefore not reliable
  evidence of a stable 20% engine difference; an immediate case-only repeat of `json-list` with the same
  harness and settings measured Elsie 34,662, Minimal APIs 39,351 and Carter 29,066 under load average
  6–8. Treat gaps smaller than run-to-run noise as unresolved; no runs or frameworks were excluded.
- **Response headers differ by framework default and are not normalized away.** For `/plaintext` the
  raw response was 216 bytes from Elsie (`Vary: Accept`, `X-Request-Id`, `Date`, `Content-Type`,
  `Connection: keep-alive`, `Content-Length`) vs 147 bytes from Minimal APIs (`Content-Length`,
  `Content-Type`, `Date`, `Server: Kestrel`). For `/header-cookie` Elsie sent 297 bytes (cookie with
  `HttpOnly; Secure; SameSite=Lax` plus `X-Request-Id`/`Vary`) vs 196 bytes from Minimal APIs
  (`Set-Cookie: bench=1; path=/` plus `Server: Kestrel`). Extra bytes and header processing affect RPS and
  latency.
- All 42 framework/case cells have `errors=0` and `verified=true`. Bodies are compared byte-for-byte to
  the shared contract in `Elsie.Bench.Contract/BenchData.cs` and to the canonical body of the first
  framework for each case; `header-cookie` also checks `X-Benchmark` and `Set-Cookie` values.
- Elsie runs with metrics, tracing, access logging, request logging and the startup banner off. All
  apps run in Production with workstation concurrent GC. Elsie still emits its default request-id
  header and content-negotiation `Vary` header; these are documented, not stripped, so the comparison
  reflects each framework's real defaults.
- `env.GitCommit` is empty in the JSON when git metadata cannot be read in the measurement shell; the
  source version is the commit that contains this file.

## Optimization and change log

Changes made while building the harness and addressing Elsie hot-path gaps (no public API changes, no
third-party runtime dependencies added to library projects):

- **Request path / host**
  - Added a shared `ConnectionWatchdog` polling loop and flag-based `DisconnectWatcher` to remove
    per-request timers and linked cancellation sources from the hot path.
  - Refactored HTTP/1.1 reading around a buffered connection buffer with a synchronous
    `TryReadBuffered`/direct-parse fast path (no header block copy when the whole request is buffered),
    partial-header buffering, and an inline synchronous read loop in `ConnectionHandler`.
  - Added `Http1ResponseWriter` fast paths: synchronous `ValueTask` completion, pooled `ByteBuffer`
    with `ref` append helpers, combined header+small-body writes, and duplicate timing/header detection.
  - Gated observability work (tracing, metrics, access/request logs) and added non-async fast paths in
    `HostDispatch.ProcessAsync`/`ProcessCoreAsync` and `ElsieDispatcher.DispatchValueTaskAsync`.
  - Added a zero-copy path for request bodies already fully buffered in the connection prefix
    (`IElsieBufferedRequestBody`) used by `ElsieRequest.BufferBodyAsync`.
- **Routing / binding / dispatch**
  - Compact inline/ParsedHeaderCollection headers, interned common methods/header names/header values,
    static route lookup cache, synchronous endpoint handler path (`RouteDescriptor.SyncHandler`), sync
    exception-handler fast path, lazy `ElsieRequest` extras/views, and shared `ElsieContext.Settings`.
  - Lazy response header/list fields, fresh result header adoption in `ElsieHttpResponse.FromDispatch`,
    in-place Accept negotiation handling, and live gRPC trailers view.
- **Allocation movement**
  - An allocation probe during this work measured plaintext allocations down from about 3,753 B to
    about 1,499 B per request; json was about 1,479 B and json-list about 2,005 B per request at that
    point (before the last body/reader/writer fast paths).

## Regression tests added

- `tests/Elsie.Tests/FastPathRegressionTests.cs` — compact header merge/injection rejection, static
  route cache, parameter binding, fresh header/cookie merge, 204 empty body, live streaming trailers,
  lazy request views, and wildcard Accept behavior.
- `tests/Elsie.Web.Tests/FastPathWireTests.cs` — reader ValueTask/Task parity, empty Content-Length,
  large headers, query parsing, writer empty/large/header-cookie output, and fully/partially buffered
  request-body consumption.
- `tests/Elsie.Tests/SecureCookieTests.cs` — stabilized the tampered-cookie test so base64 padding
  changes cannot make the test flaky.

Repository verification for this change: `dotnet format Elsie.sln --verify-no-changes --no-restore`,
`dotnet build Elsie.sln -c Release --no-restore` (0 warnings, 0 errors), and `dotnet test Elsie.sln -c
Release --no-build -m:1` (all test projects pass; 983 tests total).
