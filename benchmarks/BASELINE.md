# Benchmarks baseline

Machine: local agent host · Runtime: .NET 10 · Job: ShortRun (informational, **not CI-gated**).

These are 0.3-era BenchmarkDotNet microbenchmarks for the framework core (no sockets). The
current end-to-end HTTP/1.1 comparison against other frameworks lives in
[`benchmarks/RESULTS.md`](RESULTS.md) and [`docs/benchmarks.md`](../docs/benchmarks.md). The tables
below are kept as the regression reference parsed by `.github/workflows/benchmarks.yml`; they have
not been re-baselined for 0.6.

## Framework path (route + dispatch + views)

After 0.3 routing/dispatch work (expanded ~60-route table).

### RouteMatchBenchmarks

| Method | Mean | Allocated |
|--------|------|-----------|
| Static | 26.53 ns | 72 B |
| StaticDeep | 188.35 ns | 272 B |
| Constrained | 289.26 ns | 736 B |
| Parameter | 173.12 ns | 432 B |
| CatchAll | 230.44 ns | 576 B |
| Miss | 96.54 ns | 232 B |

### DispatchBenchmarks

| Method | Mean | Allocated |
|--------|------|-----------|
| Ping | 317.5 ns | 880 B |
| Constrained | 570.7 ns | 1224 B |

### ViewRenderBenchmarks

| Method | Mean | Allocated |
|--------|------|-----------|
| RenderHome | 2.220 us | 2.27 KB |

```bash
dotnet run -c Release --project benchmarks/Elsie.Benchmarks -f net10.0 -- --job short
```

## Host (HTTP/1.1) — how to measure

The current custom-host comparison is the repo harness in `benchmarks/` (Elsie, ASP.NET Core
Minimal APIs, MVC, FastEndpoints, Carter, GenHTTP); see [RESULTS.md](RESULTS.md) for the latest
published run, host load, and remaining gaps. Use `benchmarks/run.sh` for an end-to-end run and do
not claim “always faster than Kestrel” without published side-by-side numbers on the same machine.
The microbench tables above cover framework core only (no sockets); host RPS also depends on
connection handling, TLS, and body size.
