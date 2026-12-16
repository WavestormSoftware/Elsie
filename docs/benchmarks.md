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
  case is the median of the runs.
- Fixed connections: 32 persistent HTTP/1.1 keep-alive connections, default runner settings in
  `benchmarks/run.sh` (warmup 2s, measurement 5s, 3 runs, median reported; adjust with arguments).
  The published results file records the exact settings used for that run.
- Own raw-socket HTTP/1.1 load generator (`benchmarks/Elsie.Bench.Load`): no wrk/hey/k6 dependency.
  It sends the same request headers to every server (`Host`, `Connection: keep-alive`, `Accept: */*`,
  `Accept-Encoding: identity`; POST adds JSON content type/length), validates each response status
  and body, checks custom header/cookie when applicable, and handles chunked responses and
  reconnects.
- Production environment, workstation concurrent GC (`DOTNET_gcServer=0`, `DOTNET_gcConcurrent=1`)
  for every server. Logging is off. Elsie metrics and tracing are disabled (no listeners or enabled
  instruments), along with request logging, startup banner and request-log lines; keep-alive cap is
  unlimited for the benchmark.
- Same response body sizes per case; framework response headers differ slightly (for example Elsie
  sends `X-Request-Id`, `Vary: Accept`, `Date`, `Connection` and `Content-Length`, while Kestrel may
  use chunked encoding and adds `Server`). These differences are part of each framework's default
  behavior and are reported honestly rather than normalized away.
- The harness measures one session; shared CI/VM hosts can be noisy. Use medians, keep other work off
  the machine during a run, and compare frameworks measured in the same session.

## Reproduce

From the repository root:

```bash
# Defaults from benchmarks/run.sh: all frameworks/cases, 32 connections, 2s warmup, 5s, 3 runs
bash benchmarks/run.sh

# Explicit, same shape as the published run
bash benchmarks/run.sh --framework all --case all --connections 32 --warmup 2 --duration 5 --runs 3 --output benchmarks/results.json

# One framework or one case while developing
bash benchmarks/run.sh --framework Elsie --case plaintext --connections 32 --warmup 2 --duration 5 --runs 3 --output /tmp/elsie-plaintext.json
bash benchmarks/run.sh --framework all --case all --probe-only
```

The runner is also callable directly after building the apps in Release:

```bash
dotnet benchmarks/Elsie.Bench.Runner/bin/Release/net10.0/Elsie.Bench.Runner.dll \
  --root . --framework all --case all --connections 32 --warmup 2 --duration 5 --runs 3 \
  --output benchmarks/results.json
```

CI keeps the harness compiling on every push/PR through the `benchmarks` workflow, and exposes a
manual `workflow_dispatch` job that runs the matrix and uploads `benchmarks/results.json`. See
[`benchmarks/README.md`](../benchmarks/README.md) for harness details.

## Results

The latest tables (RPS and p99 latency by case and framework, environment, framework versions,
method, and the optimization/change log) are in
[`benchmarks/RESULTS.md`](../benchmarks/RESULTS.md).

## See also

- [Request lifecycle](lifecycle.md)
- [Hosting and AOT](hosting-and-aot.md)
- [Observability](observability.md)
- [Development](development.md)
- [Architecture](architecture.md)
