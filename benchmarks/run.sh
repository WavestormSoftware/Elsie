#!/usr/bin/env bash
# Build the benchmark apps and run the HTTP/1.1 matrix harness.
# Usage: benchmarks/run.sh [runner options...]
# Example: benchmarks/run.sh --framework all --case all --connections 32 --warmup 2 --duration 5 --runs 3 --output benchmarks/results.json
set -euo pipefail

cd "$(dirname "${BASH_SOURCE[0]}")/.."

projects=(
  benchmarks/Elsie.Bench.Contract/Elsie.Bench.Contract.csproj
  benchmarks/Elsie.Bench.Load/Elsie.Bench.Load.csproj
  benchmarks/Elsie.Bench.Runner/Elsie.Bench.Runner.csproj
  benchmarks/Elsie.Bench.App.Elsie/Elsie.Bench.App.Elsie.csproj
  benchmarks/Elsie.Bench.App.MinimalApi/Elsie.Bench.App.MinimalApi.csproj
  benchmarks/Elsie.Bench.App.Mvc/Elsie.Bench.App.Mvc.csproj
  benchmarks/Elsie.Bench.App.FastEndpoints/Elsie.Bench.App.FastEndpoints.csproj
  benchmarks/Elsie.Bench.App.Carter/Elsie.Bench.App.Carter.csproj
  benchmarks/Elsie.Bench.App.GenHttp/Elsie.Bench.App.GenHttp.csproj
)

for project in "${projects[@]}"; do
  dotnet build "$project" -c Release --nologo -v:q
done

args=("$@")
if [ "${#args[@]}" -eq 0 ]; then
  args=(--framework all --case all --connections 32 --warmup 2 --duration 5 --runs 3 --output benchmarks/results.json)
fi

exec dotnet benchmarks/Elsie.Bench.Runner/bin/Release/net10.0/Elsie.Bench.Runner.dll --root . "${args[@]}"
