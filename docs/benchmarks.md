# Benchmarks

Elsie ships an honest, reproducible HTTP/1.1 benchmark harness under
[`benchmarks/`](../benchmarks/) and publishes its latest results in
[`benchmarks/RESULTS.md`](../benchmarks/RESULTS.md). The harness and apps are outside
`Elsie.sln`; the Elsie library projects still have no third-party dependencies.

## What is measured

All apps serve the same wire contract from [`benchmarks/Elsie.Bench.Contract/BenchData.cs`](../benchmarks/Elsie.Bench.Contract/BenchData.cs):

| Case | Request | Expected body |
|------|---------|---------------|
| `plaintext` | `GET /plaintext` | `Hello, World!` (`text/plain; charset=utf-8`) |
| `json` | `GET /json` | `{"message":"Hello, World!"}` |
| `param` | `GET /users/42` | `user:42` |
| `query` | `GET /query?name=Ada&role=admin` | `{"name":"Ada","role":"admin"}` |
| `post-json` | `POST /echo` with `{"name":"Ada","age":37}` | `{"name":"Ada","age":37}` |
| `header-cookie` | `GET /header-cookie` | `Hello, World!` + `X-Benchmark: elsie` + `Set-Cookie: bench=1; Path=/` |
| `json-list` | `GET /json-list` | 10-item JSON array (`Item 1` … `Item 10`) |

The harness checks status, exact response bytes, canonical equality across frameworks, and the
header/cookie contract in code. It never reports a case as verified if a response differs or if any
request errors.

## Compared frameworks

| App | Why it is included |
|-----|--------------------|
| Elsie | This repository's own HTTP/1.1 host + router + result pipeline |
| ASP.NET Core Minimal APIs | The default modern .NET HTTP baseline on Kestrel |
| ASP.NET Core MVC | The controller/middleware-heavy ASP.NET Core path |
| FastEndpoints | Popular request-endpoint framework on ASP.NET Core |
| Carter | Minimal-API module framework (Carter 10.0.0 is the net10 line) |
| GenHTTP | Independent non-ASP.NET HTTP server/framework |

NuGet resolves the comparison package versions at run time from each benchmark app's package
references during restore/build; the exact versions observed for the published run are recorded in
[`benchmarks/RESULTS.md`](../benchmarks/RESULTS.md). The Elsie project has no third-party runtime
dependencies; benchmark apps are only for measurement.

## Method

- Release builds (`-c Release`).
- One server process at a time; the server is restarted between cases and between measurement rounds.
  Each case is measured in interleaved rounds across frameworks inside one runner session; the
  framework order is rotated each round so host-load drift and position bias do not consistently
  favor one server. Each server gets one warmup and one measured run per round; the reported value per
  case is the median of the runs. The published run uses **6 runs per case/framework** (two repetitions
  of 3 interleaved rounds) and reports the median.
- Fixed connections: 32 persistent HTTP/1.1 keep-alive connections. `benchmarks/run.sh` defaults are
  warmup 2s, measurement 5s, 3 runs (adjust with arguments); the published run used warmup 1s,
  measurement 2s, 6 runs. The published results file records the exact settings used for that run.
- Host load from `/proc/loadavg` (1/5/15-minute averages) is read before every framework/case launch,
  printed by the runner, and stored on every run in `benchmarks/results.json` (`HostLoad1/5/15`). Runs
  are only published when the host is quiet; `benchmarks/RESULTS.md` states the measured load and any
  observed noise.
- Own raw-socket HTTP/1.1 load generator (`benchmarks/Elsie.Bench.Load`): no wrk/hey/k6 dependency.
  It sends the same request headers to every server (`Host`, `Connection: keep-alive`, `Accept: */*`,
  `Accept-Encoding: identity`; POST adds JSON content type/length), validates each response status
  and body, checks custom header/cookie when applicable, and handles chunked responses and
  reconnects.
- Production environment, workstation concurrent GC (`DOTNET_gcServer=0`, `DOTNET_gcConcurrent=1`)
  for every server. Logging is off. Elsie metrics and tracing are disabled (no listeners or enabled
  instruments), along with request logging, startup banner and request-log lines; keep-alive cap is
  unlimited for the benchmark.
- Same response body sizes per case. Header fairness: the Elsie benchmark app disables the optional
  `X-Request-Id` response header (`RequestId.Enabled = false`) and automatic content-negotiation
  `Vary: Accept` (`AutomaticContentNegotiation = false`) so response header sizes match the other apps
  as closely as practical. Explicit `ElsieResults.Negotiate` still negotiates. Remaining framework
  defaults (`Date`, `Connection`, `Content-Length`, Kestrel `Server`/chunked encoding) are not
  normalized away and are reported honestly.
- Shared CI/VM hosts can be noisy. Use medians, record the host load before each run, keep other work
  off the machine during a run, and compare frameworks measured in the same session.

## Reproduce

From the repository root:

```bash
# Defaults from benchmarks/run.sh: all frameworks/cases, 32 connections, 2s warmup, 5s, 3 runs
bash benchmarks/run.sh

# Explicit, same shape as the published run
bash benchmarks/run.sh --framework all --case all --connections 32 --warmup 1 --duration 2 --runs 6 --output benchmarks/results.json

# One framework or one case while developing
bash benchmarks/run.sh --framework Elsie --case plaintext --connections 32 --warmup 2 --duration 5 --runs 3 --output /tmp/elsie-plaintext.json
bash benchmarks/run.sh --framework all --case all --probe-only
```

The runner is also callable directly after building the apps in Release:

```bash
dotnet benchmarks/Elsie.Bench.Runner/bin/Release/net10.0/Elsie.Bench.Runner.dll \
  --root . --framework all --case all --connections 32 --warmup 1 --duration 2 --runs 6 \
  --output benchmarks/results.json
```

CI keeps the harness compiling on every push/PR through the `benchmarks` workflow, and exposes a
manual `workflow_dispatch` job that runs the matrix and uploads `benchmarks/results.json`. See
[`benchmarks/README.md`](../benchmarks/README.md) for harness details.

## Results

The latest published session (2026-12-16, idle host load 0.38/2.31/3.89 before the run; the runner
recorded `/proc/loadavg` before each of the 252 controlled runs, 0.38–10.81 as the benchmark's own
server/load generator used the 2 vCPUs) is in [`benchmarks/RESULTS.md`](../benchmarks/RESULTS.md)
and [`benchmarks/results.json`](../benchmarks/results.json). All 42 cells verified with `errors=0`.
Median RPS over 6 interleaved runs (2 repetitions of 3 rounds):

| Case | Elsie | ASP.NET Core Minimal APIs | ASP.NET Core MVC | FastEndpoints | Carter | GenHTTP | Best | Elsie % of best |
|---|---:|---:|---:|---:|---:|---:|---|---:|
| `plaintext` | 102,248 | 72,788 | 46,627 | 75,637 | 78,977 | 66,377 | Elsie | 100.0% |
| `json` | 80,020 | 75,910 | 39,213 | 60,253 | 68,066 | 63,512 | Elsie | 100.0% |
| `param` | 88,711 | 80,788 | 26,193 | 65,053 | 68,339 | 62,316 | Elsie | 100.0% |
| `query` | 56,146 | 61,768 | 20,040 | 37,626 | 51,932 | 47,900 | Minimal APIs | 90.9% |
| `post-json` | 31,243 | 30,889 | 15,040 | 21,261 | 28,736 | 24,455 | Elsie | 100.0% |
| `header-cookie` | 69,243 | 51,109 | 29,541 | 51,129 | 59,430 | 52,598 | Elsie | 100.0% |
| `json-list` | 55,368 | 43,099 | 26,810 | 41,418 | 48,752 | 50,047 | Elsie | 100.0% |

Elsie is fastest in 6 of 7 cases. The remaining gap is `query` (9.1% behind Minimal APIs in this
session; p99 2.282 vs 2.233 ms), but it is not stable: an immediate focused `--case query --runs 6`
repeat measured Elsie 61,059 vs Minimal APIs 52,836 RPS (+15.6%), and the earlier full session also had
Elsie ahead on `query` (44,801 vs 39,014). Treat single-session gaps of that size as unresolved noise
on the shared 2-vCPU VM; no query-path code gap was identified. `json-list` is no longer behind: Elsie
measured 55,368 vs Carter 48,752 RPS (+13.6%), up from Elsie 64,024 vs Carter 58,924 (+8.7%) in the
earlier session. p99 latency on several cases is slightly higher for Elsie than Minimal APIs while
RPS is higher; see `RESULTS.md` for the full p99 table, per-case load, environment and change log.

The earlier full-matrix session (start load 1.14) was not published because it was slower/noisier.
Header fairness: the benchmark Elsie app disables `X-Request-Id` and automatic `Vary: Accept`; remaining
framework header differences (`Date`, `Connection`, `Content-Length`, Kestrel `Server`/chunked) are not
normalized away.

Full tables (RPS and p99 latency by case and framework, environment, framework versions, method, and
the optimization/change log) are in [`benchmarks/RESULTS.md`](../benchmarks/RESULTS.md).

## See also

- [Request lifecycle](lifecycle.md)
- [Hosting and AOT](hosting-and-aot.md)
- [Observability](observability.md)
- [Development](development.md)
- [Architecture](architecture.md)
