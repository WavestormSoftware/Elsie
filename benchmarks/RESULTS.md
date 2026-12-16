# Elsie HTTP/1.1 benchmark results

Measured on **2026-12-16** (UTC) with the repo harness in `benchmarks/`. The raw,
machine-readable session is in [`benchmarks/results.json`](results.json). All 42
framework/case cells verified: status, byte-for-byte body, canonical body equality across
frameworks, and the custom header/cookie contract passed with zero errors across all 252 measured runs.

Method, case definitions, and reproduce steps are in [docs/benchmarks.md](../docs/benchmarks.md).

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
restore/build. The versions above were observed in the restored `project.assets.json` files. Elsie library
projects have no third-party runtime dependencies; benchmark apps are only for measurement.

## Exact command

```bash
dotnet benchmarks/Elsie.Bench.Runner/bin/Release/net10.0/Elsie.Bench.Runner.dll \
  --root . --framework all --case all \
  --connections 32 --warmup 1 --duration 2 --runs 6 \
  --output benchmarks/results.json
```

Equivalent after `benchmarks/run.sh` builds the Release apps/runner:

```bash
bash benchmarks/run.sh --framework all --case all \
  --connections 32 --warmup 1 --duration 2 --runs 6 \
  --output benchmarks/results.json
```

Config recorded in the JSON: **32 persistent HTTP/1.1 keep-alive connections**, 1 s warmup, 2 s measured
run, **6 runs per framework/case** (two repetitions of 3 interleaved rounds), median reported, one server
process at a time. The server is restarted between every measurement round and case. Rounds are interleaved
across frameworks and each framework's position is rotated every round so host-load drift and position bias
do not always hit the same server. The load generator is the repo's raw-socket client; every response is
validated per request (not only in the probe). Each framework/case cell has 6 measured runs; 6 frameworks ×
7 cases × 6 runs = 252 runs, all `errors=0` and `verified=true`.

## Host load and session selection

- Idle host load immediately before the run: **0.38 / 2.31 / 3.89** (1/5/15-minute averages from
  `/proc/loadavg`) with no other workloads active in the container.
- The runner read `/proc/loadavg` immediately before every framework/case server launch and stored it on
  every run (`HostLoad1/5/15` in `benchmarks/results.json`). The 252 recorded 1-minute values ranged from
  **0.38 to 10.81 (median 8.25)** as the benchmark's own server and raw-socket load generator saturated the
  two vCPUs; 1-minute load average stays elevated while those processes run.
- Two complete 6-run full-matrix sessions were executed. The earlier session (starting load 1.14, 1-minute
  recorded values median 6.28 / max 9.95) was slower and noisier and is **not published here**. The session
  above is the quieter one (idle host 0.38 at start) and is the published `benchmarks/results.json`.
- Per-case recorded 1-minute load (min / median / max over the 36 runs in that case):

| Case | Load 1 min / median / max |
|---|---:|
| `plaintext` | 0.38 / 5.64 / 8.02 |
| `json` | 6.05 / 7.09 / 8.23 |
| `param` | 6.71 / 8.49 / 9.96 |
| `query` | 7.53 / 8.31 / 9.29 |
| `post-json` | 7.41 / 8.57 / 9.23 |
| `header-cookie` | 7.71 / 8.69 / 10.36 |
| `json-list` | 7.57 / 8.74 / 10.81 |

## Header fairness

The benchmark Elsie app sets `ElsieOptions.AutomaticContentNegotiation = false` and
`ElsieRequestIdOptions.Enabled = false`, so its responses no longer add the optional `Vary: Accept` or
`X-Request-Id` headers. Explicit `ElsieResults.Negotiate` still negotiates. Remaining framework defaults
(`Date`, `Connection`, `Content-Length`, Kestrel `Server`/chunked encoding) are not normalized away. Response
body sizes are identical per case and all bodies are checked byte-for-byte in the harness.

## Requests per second (median of 6 runs)

| Case | Elsie | ASP.NET Core Minimal APIs | ASP.NET Core MVC | FastEndpoints | Carter | GenHTTP | Best | Elsie % of best |
|---|---:|---:|---:|---:|---:|---:|---|---:|
| `plaintext` | 102,248 | 72,788 | 46,627 | 75,637 | 78,977 | 66,377 | Elsie (102,248) | 100.0% |
| `json` | 80,020 | 75,910 | 39,213 | 60,253 | 68,066 | 63,512 | Elsie (80,020) | 100.0% |
| `param` | 88,711 | 80,788 | 26,193 | 65,053 | 68,339 | 62,316 | Elsie (88,711) | 100.0% |
| `query` | 56,146 | 61,768 | 20,040 | 37,626 | 51,932 | 47,900 | ASP.NET Core Minimal APIs (61,768) | 90.9% |
| `post-json` | 31,243 | 30,889 | 15,040 | 21,261 | 28,736 | 24,455 | Elsie (31,243) | 100.0% |
| `header-cookie` | 69,243 | 51,109 | 29,541 | 51,129 | 59,430 | 52,598 | Elsie (69,243) | 100.0% |
| `json-list` | 55,368 | 43,099 | 26,810 | 41,418 | 48,752 | 50,047 | Elsie (55,368) | 100.0% |

## p99 latency (ms, median of 6 runs)

| Case | Elsie | ASP.NET Core Minimal APIs | ASP.NET Core MVC | FastEndpoints | Carter | GenHTTP |
|---|---:|---:|---:|---:|---:|---:|
| `plaintext` | 1.342 | 1.236 | 1.799 | 1.261 | 1.280 | 1.979 |
| `json` | 1.625 | 1.231 | 2.234 | 1.504 | 1.550 | 1.976 |
| `param` | 1.418 | 1.197 | 3.034 | 1.615 | 1.470 | 1.958 |
| `query` | 2.282 | 2.233 | 4.343 | 3.092 | 2.303 | 2.784 |
| `post-json` | 3.793 | 3.491 | 6.002 | 4.197 | 3.510 | 4.964 |
| `header-cookie` | 2.253 | 2.611 | 3.471 | 2.586 | 2.280 | 2.890 |
| `json-list` | 3.211 | 3.053 | 3.693 | 2.998 | 2.497 | 2.934 |

## Honest summary / remaining gaps

- **Elsie was fastest in 6 of 7 cases** in the published session (`plaintext`, `json`, `param`,
  `post-json`, `header-cookie`, `json-list`). Elsie p99 is slightly higher than Minimal APIs on several
  cases (for example `plaintext` 1.342 vs 1.236 ms, `json` 1.625 vs 1.231 ms) while RPS is higher.
- **`query` was 9.1% behind in this full session (56,146 vs 61,768 RPS for Minimal APIs; p99 2.282 vs
  2.233 ms)**, but the gap is not stable. An immediate focused repeat with the same settings and arguments
  (`--case query --runs 6`, start load 1.76, recorded 1-minute load 1.8–7.7 while its server/loadgen ran)
  measured Elsie 61,059 vs Minimal APIs 52,836 RPS (+15.6% for Elsie) and Carter 52,302; the earlier full
  session also had Elsie ahead on `query` (44,801 vs Minimal APIs 39,014). No query-path code gap was
  identified, and no `query` optimization was applied; treat single-session gaps of this size as unresolved
  run-to-run noise on a shared 2-vCPU VM.
- **`json-list` is not behind anymore.** The previous session's Carter lead did not reproduce: the
  published session measured Elsie 55,368 vs Carter 48,752 RPS (**+13.6%**; +28.4% over Minimal APIs) and
  the earlier session measured Elsie 64,024 vs Carter 58,924 RPS (+8.7%). The fast-path work below closed
  that gap.
- **Shared 2-vCPU VM noise and load**: no runs were excluded from the published session, but the 1-minute
  load average rose as the benchmark itself saturated both vCPUs. Per-run spread can be large; medians of 6
  interleaved runs are reported. Do not treat small single-session differences as stable engine gaps.
- **Headers are closer, not identical**: the benchmark Elsie app no longer emits `X-Request-Id` or
  `Vary: Accept`; Kestrel still adds `Server`/may use chunked encoding, and Elsie emits `Date`, `Connection`
  and `Content-Length`. Response bodies are identical per case.
- All 42 framework/case cells have `errors=0` and `verified=true`. Bodies are compared byte-for-byte to
  the shared contract in `Elsie.Bench.Contract/BenchData.cs` and to the canonical body of the first
  framework for each case; `header-cookie` also checks `X-Benchmark` and `Set-Cookie` values.
- `env.GitCommit` is empty in the JSON when git metadata cannot be read in the measurement shell; the
  source version is the commit that contains this file.

## Optimization and change log

Changes made while building the harness and addressing Elsie hot-path gaps (no new third-party runtime
dependencies added to library projects; additive options only):

- **Request path / host**
  - Added a shared `ConnectionWatchdog` polling loop and flag-based `DisconnectWatcher` to remove
    per-request timers and linked cancellation sources from the hot path.
  - Refactored HTTP/1.1 reading around a buffered connection buffer with a synchronous
    `TryReadBuffered`/direct-parse fast path (no header block copy when the whole request is buffered),
    partial-header buffering, and an inline synchronous read loop in `ConnectionHandler`.
  - Added `Http1ResponseWriter` fast paths: synchronous `ValueTask` completion, pooled `ByteBuffer`
    with `ref` append helpers, combined header+small-body writes, and duplicate timing/header detection.
  - Added non-async fast paths in `HostDispatch.ProcessAsync`/`ProcessCoreAsync` and
    `ElsieDispatcher.DispatchValueTaskAsync`; generic host failures now return Production 500 Problem
    Details instead of dropping the connection or leaking stack traces.
  - Added a zero-copy path for request bodies already fully buffered in the connection prefix
    (`IElsieBufferedRequestBody`) used by `ElsieRequest.BufferBodyAsync`.
- **Routing / binding / dispatch**
  - Compact inline/ParsedHeaderCollection headers, interned common methods/header names/header values,
    static route lookup cache, synchronous endpoint handler path (`RouteDescriptor.SyncHandler`), sync
    exception-handler fast path, lazy `ElsieRequest` extras/views, and shared `ElsieContext.Settings`.
  - Lazy response header/list fields, fresh result header adoption in `ElsieHttpResponse.FromDispatch`,
    in-place Accept negotiation handling, and live gRPC trailers view.
  - Added `ElsieOptions.AutomaticContentNegotiation` and `ElsieRequestIdOptions.Enabled`; the benchmark
    Elsie app disables both for fair response headers. Request-body disposal now runs on every exit path;
    WebSocket handlers observe client disconnects; TLS handshakes are bounded by `RequestHeadersTimeout`.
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
- `tests/Elsie.Tests/SecurityHeadersTests.cs` — CSP nonce placeholder replacement per request.
- `tests/Elsie.Web.Tests/DevelopmentExperienceTests.cs` — Production renders generic 500 for early
  attacher failures (no stack trace or exception details).
- `tests/Elsie.Web.Tests/TlsAndHttp2Tests.cs` — unresponsive TLS client is closed after
  `RequestHeadersTimeout`.
- `tests/Elsie.Web.Tests/RequestPathQcTests.cs` — WebSocket handler cancellation observes client
  disconnect; early exit with unread request body returns 400 and keeps the server healthy.
- `tests/Elsie.Cli.Tests/ScaffoldBuildTests.cs` — child `dotnet` builds disable MSBuild node reuse and the
  MSBuild server so persistent nodes cannot hold the test's stdout/stderr pipes open.

Repository verification for this change: `dotnet format Elsie.sln --verify-no-changes --no-restore`,
`dotnet build Elsie.sln -c Release --no-restore` (0 warnings, 0 errors), and
`dotnet test Elsie.sln -c Release --no-build -m:1` (all test projects pass; **988** tests
total).
