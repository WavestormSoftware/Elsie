# Elsie samples

Standalone demo apps. During development each folder builds against the repo `src/` projects (project references) so samples always exercise the current API. When releasing, swap the `ProjectReference` entries back to `PackageReference` pins to publish self-contained copies.

```bash
# requires .NET 10 SDK + nuget.org
cd Elsie.Sample.HelloWorld
dotnet run
```

With the Elsie CLI installed (`dotnet tool install -g Elsie.Cli`), you can also run `elsie dev` and `elsie routes` from any sample folder. Samples use project references, so the current repo source is used directly.

| Sample | Packages | Try |
|--------|----------|-----|
| [Elsie.Sample.HelloWorld](Elsie.Sample.HelloWorld) | `Elsie` | `GET /` · `/hello/Ada` |
| [Elsie.Sample.Hello](Elsie.Sample.Hello) | `Elsie` | DI, constraints, pipelines |
| [Elsie.Sample.Api](Elsie.Sample.Api) | `Elsie`, `Elsie.Validation` | CRUD + API key + OpenAPI `/scalar` |
| [Elsie.Sample.Views](Elsie.Sample.Views) | `Elsie`, `Elsie.Views` | Fluid/Liquid home page |
| [Elsie.Sample.Dashboard](Elsie.Sample.Dashboard) | + Auth, Validation, Views | Cookie login, form CSRF (`ada@elsie.dev` / `pass`) |
| [Elsie.Sample.Full](Elsie.Sample.Full) | + Auth, Cors, Validation, Views | Kitchen sink (`ada` / `pass`, `GET /csrf`) |
| [Elsie.Sample.Data](Elsie.Sample.Data) | `Elsie`, `Elsie.Data`, `Elsie.Data.Sqlite` | SQLite migrations, `GET/POST /notes`, transactional seed |
| [Elsie.Sample.Grpc](Elsie.Sample.Grpc) | `Elsie`, `Elsie.Grpc` | Native gRPC Greeter (unary + streaming) |
| [Elsie.Sample.Http3](Elsie.Sample.Http3) | `Elsie` | HTTP/3 over QUIC, WebSocket over h3 (`CONNECT /ws`) |

For a published, self-contained copy, replace the `ProjectReference` entries with `PackageReference Include="Elsie" Version="0.6.0-beta.1" />` (and per-sample packages) — see the `Elsie.Templates` output for a reference shape. Handlers use the bound-delegate style (`(Guid id) => ...`, `(Todo body) => ...`) and return values directly (`"ok"`, anonymous objects, `ElsieResults.*`); modules, groups and the fluent host stay the same.

Copy **the whole sample directory** (including `Views/` / `wwwroot/` when present).

## Coding agents

When an agent works on a sample, point it at `AGENTS.md` at the repository root, install the Elsie MCP server (`dotnet tool install -g Elsie.Mcp`) so it can search the bundled docs/API and show templates offline, or run `elsie skill` from a sample folder to copy the self-contained skill to `./.claude/skills/elsie`. See [docs/mcp.md](../docs/mcp.md).
