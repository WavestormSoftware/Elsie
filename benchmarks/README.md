# Elsie HTTP benchmark harness

This directory contains an end-to-end HTTP/1.1 benchmark suite for Elsie and five other .NET web
frameworks. It measures requests per second and latency percentiles with a fixed number of
persistent connections, a shared wire contract, and byte-for-byte response validation.

Published results: [RESULTS.md](RESULTS.md) · Method and reproduce steps:
[docs/benchmarks.md](../docs/benchmarks.md) · Machine-readable output: `benchmarks/results.json`
(created when the runner runs).

## Apps

All apps are SDK projects under `benchmarks/` and are intentionally **not** in `Elsie.sln`. They have
their own `Directory.Build.props` and package version settings. Elsie's library projects still have
no third-party dependencies; the comparison apps use their own NuGet packages, and NuGet resolves
those versions at run time during restore/build.

| App | Framework | Notes |
|-----|-----------|-------|
| `Elsie.Bench.App.Elsie` | Elsie | Own HTTP/1.1 host; startup banner, access logging, request log and metrics/tracing disabled; `RequestId.Enabled = false` and `AutomaticContentNegotiation = false` to match response headers; `KeepAliveMaxRequests = 0` |
| `Elsie.Bench.App.MinimalApi` | ASP.NET Core Minimal APIs | Kestrel, routing + `Results` helpers |
| `Elsie.Bench.App.Mvc` | ASP.NET Core MVC | Controller-based routing/actions |
| `Elsie.Bench.App.FastEndpoints` | FastEndpoints | Endpoint classes over ASP.NET Core |
| `Elsie.Bench.App.Carter` | Carter | `ICarterModule` over ASP.NET Core Minimal APIs |
| `Elsie.Bench.App.GenHttp` | GenHTTP | `GenHTTP.Full` standalone HTTP server |

Every app implements the same seven cases from `Elsie.Bench.Contract/BenchData.cs`:

`plaintext`, `json`, `param`, `query`, `post-json`, `header-cookie`, `json-list`.

The response bodies, status codes, and (for `header-cookie`) the custom response header and cookie
are asserted in the harness. The load generator is a raw-socket HTTP/1.1 keep-alive client
(`Elsie.Bench.Load`) so all servers face the same request bytes and connection behavior.

## Running

From the repository root (Linux/macOS):

```bash
bash benchmarks/run.sh
```

With explicit settings:

```bash
bash benchmarks/run.sh --framework all --case all --connections 32 --warmup 2 --duration 5 --runs 3 --output benchmarks/results.json
```

Single framework/case while iterating:

```bash
bash benchmarks/run.sh --framework Elsie --case plaintext --connections 32 --warmup 1 --duration 2 --runs 3 --output /tmp/elsie.json
bash benchmarks/run.sh --framework all --case all --probe-only
```

`run.sh` builds every benchmark app and the runner in Release, then executes
`Elsie.Bench.Runner.dll --root . ...`. The runner:

- launches one server process per framework/case on a loopback port from 5190 upward;
- probes the response contract with `HttpClient` before measuring;
- measures each case in interleaved rounds across frameworks and rotates each framework's position
  every round so host-load drift and position bias do not consistently hit the same server;
- starts a fresh server for every measurement round, runs warmup then one measured run, and records
  the median RPS and p50/p75/p90/p99 latency over the rounds (3 by default; the published run uses 6
  runs as two repetitions of 3 interleaved rounds);
- reads host load from `/proc/loadavg` before every framework/case launch and stores it on each run
  (`HostLoad1/5/15`);
- stops and restarts the server between cases and rounds, and writes a JSON report with environment
  details, per-run metrics, host load, medians, canonical bodies, and verification status.

Server processes receive `BENCH_URL=http://127.0.0.1:<port>`, `DOTNET_ENVIRONMENT=Production`,
`DOTNET_gcServer=0`, `DOTNET_gcConcurrent=1`, and logging level `None`. Elsie also has metrics and
tracing inactive (no listeners/metrics instruments enabled), and its landing page/console banner is
off. The benchmark Elsie app sets `AutomaticContentNegotiation = false` and `RequestId.Enabled = false`
so it does not add `Vary: Accept` or `X-Request-Id`. The default runner settings are 32 connections, 2s
warmup, 5s measurement, 3 runs; edit the arguments to suit your machine.

## Result interpretation

- Same machine, same load generator, same request bytes, same response body sizes. For header
  fairness the benchmark Elsie app disables the optional `X-Request-Id` and automatic `Vary: Accept`
  headers; remaining framework defaults (`Date`, `Connection`, `Content-Length`, Kestrel's
  `Server`/chunked encoding) are not normalized away. Custom header/cookie behavior is checked by the
  harness.
- Elsie's server runs with metrics, tracing, access logging and request-line logging off; all apps
  run in Production and Release with workstation GC.
- Run one benchmark at a time. Shared CI/VM hosts can add large run-to-run noise; use the median of
  runs and compare frameworks measured in the same session.

See [RESULTS.md](RESULTS.md) for the committed numbers and [docs/benchmarks.md](../docs/benchmarks.md)
for the full methodology, framework choices, and exact reproduce commands.
