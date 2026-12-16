# AGENTS.md — Elsie

Elsie is a small, standalone **.NET 10 HTTP module framework**. It has its own lightweight host and routing. It is **not ASP.NET** and has no Kestrel, controllers, Razor, or `Microsoft.AspNetCore.*` dependency.

## Read this first: the one handler model

Elsie apps register routes in **singleton `ElsieModule` constructors** (or on `ElsieApp`/groups) using delegates. The binder fills handler parameters by type and Elsie attributes; the return value becomes the response.

```csharp
using Elsie;
using Elsie.Web;

ElsieWeb.Run<AppModule>(args);

public sealed class AppModule : ElsieModule
{
    public AppModule()
    {
        Get("/", () => "Hello, Elsie!");
        Get("/hello/{name}", (string name) => $"Hello {name}!");
    }
}
```

For services, options, middleware, and several modules:

```csharp
using Elsie;
using Elsie.Web;
using Microsoft.Extensions.DependencyInjection;

ElsieApp.Create(args)
    .Configure(o => o.ScanEntryAssembly = false)
    .Module<AppModule>()
    .Services(s => s.AddSingleton<IClock, SystemClock>())
    .Run();
```

`ElsieApp.Create(args)` defaults to **Production**. Set `DOTNET_ENVIRONMENT=Development` or `.EnvironmentName("Development")` while developing.

## The 15 rules (do not write ASP.NET by mistake)

1. **No ASP.NET:** never add `Microsoft.AspNetCore.*` packages or namespaces, controllers, `[ApiController]`, `[HttpGet]`, `Startup.cs`, `WebApplication.CreateBuilder`, or `IActionResult`.
2. **Host setup:** use `ElsieWeb.Run<TModule>(args)` for the smallest app or `ElsieApp.Create(args)...Run()` for a configured app. Never `WebApplication.CreateBuilder(args).Services.AddControllers()`.
3. **Routes:** register routes in an `ElsieModule` constructor (`Get`, `Post`, `Put`, `Patch`, `Delete`), with `Path(...)` / `Group(...)`, or on `ElsieApp` / a group (`app.Get`, `app.Post`, `app.MapGet`). No `AddControllers()` or `MapControllers()`.
4. **One handler model:** handlers are lambdas or method groups expecting Elsie binding and return values. Do not write controller action methods or call `[FromServices]` on a controller constructor.
5. **Results:** return `string`, a POCO/record, `ElsieResult`, or `IElsieResult`. Use `ElsieResults.Ok(...)`, `ElsieResults.Problem(...)`, `ElsieResult.Redirect(...)`, `ElsieResult.Html(...)`, `ElsieResult.NotFound(...)`. Never return `IActionResult`, `Task<IActionResult>`, `OkObjectResult`, `NotFoundResult`, or `Results.*`.
6. **Lifetime:** modules are singletons. Inject singleton services in a module constructor. Resolve request-scoped services with a `[FromServices]` handler parameter or `ctx.Services` / `ctx.RequestServices`; never capture scoped services in a module constructor.
7. **Middleware:** use `app.Use(async (ctx, next) => { ... await next(); })` or a module gate `Use((Func<ElsieContext, ElsieResult?>)(...))`. Never write `UseRouting()`, `UseAuthentication()`, `UseAuthorization()`, `UseStaticFiles()`, or `UseEndpoints()`.
8. **Errors:** return Problem Details with `ElsieResults.Problem(status, title, detail)`, `ctx.Problem(...)`, `ElsieResult.ValidationProblem(errors)`, or `ctx.ValidateWithDataAnnotations(...)`. Do not use ASP.NET `ProblemDetails` types.
9. **Binding attributes:** use Elsie's `[FromRoute]`, `[FromQuery]`, `[FromHeader]`, `[FromCookie]`, `[FromBody]`, `[FromForm]`, `[FromServices]`, and `[AsParameters]` (namespace `Elsie`). Never use ASP.NET action attributes.
10. **JSON:** use `System.Text.Json`, `ctx.Json(...)`, `await ctx.BindJsonAsync<T>(ct)`, and `ElsieResults.*`. Never add Newtonsoft.Json.
11. **Views:** use `Elsie.Views` (Fluid/Liquid `.liquid` files), `AddElsieViews(...)`, and `ctx.ViewAsync("name", model, ...)`. Never use Razor, `.cshtml`, or `Views/Shared`.
12. **Data:** use `Elsie.Data` / `Elsie.Data.Sqlite` (`AddElsieDataSqlite`, `ctx.Db()`, `ElsieMigrationRunner`, `ElsieSqlMigration`) with parameterized SQL (`@name`). Do not add Entity Framework unless the project already uses it.
13. **Security:** use `AddElsieAuth`, `ElsieAuthGates`, `ElsieAuth`, `ElsiePasswordHasher`, `ctx.SignInCookieAsync(...)`, `ctx.SignOutAsync()`, and `ctx.GetUser()`. Never use ASP.NET Identity, `AddAuthentication`, or `[Authorize]`. Keep secrets out of source; never use insecure development keys outside Development.
14. **Tests:** use `ElsieInMemoryHost` (fast, no sockets) or `ElsieTestHost` (real loopback HTTP) with `services.AddElsieModule<T>()`. Never use `WebApplicationFactory` or ASP.NET `TestServer`. Test hosts disable entry-assembly scanning.
15. **Keep the framework clean:** no breaking API changes, no third-party dependencies in framework packages, 0 warnings/0 errors, and run the checks below before you say you are done. New public API needs XML docs.

## Project layout

```
src/Elsie.Core/          host-agnostic modules, routing, binding, results, middleware, jobs, auth core
src/Elsie/               ElsieApp/ElsieWeb host, server, static files, background jobs wiring
src/Elsie.Auth/          cookie/JWT auth, gates, antiforgery, password hashing, headers/HSTS
src/Elsie.Views/         Fluid/Liquid view engine (Elsie.Views)
src/Elsie.Data/          ADO.NET helpers, mapping, transactions, migrations
src/Elsie.Data.Sqlite/   SQLite provider for Elsie.Data
src/Elsie.Validation/    DataAnnotations validation helper
src/Elsie.Cors/          CORS
src/Elsie.Testing/       ElsieInMemoryHost, ElsieTestHost, assertion helpers
src/Elsie.Grpc/          native gRPC
src/Elsie.Extensions.*/  Redis, RateLimiting.Redis, Auth.Redis, OpenTelemetry
src/Elsie.Cli/           `elsie` CLI (new, dev, routes, skill)
src/Elsie.Mcp/           `elsie-mcp` stdio MCP server
tools/Elsie.DocsGen/     docs site, llms.txt/llms-full.txt, API reference generator
skills/elsie/            self-contained coding-agent skill (SKILL.md, references/, checklist.md)
docs/                    reference docs (top level) and docs/guide/ (tutorial guide)
templates/               elsie and elsie-api starter templates
samples/                 standalone demo apps
tests/                   xUnit test projects
```

## Exact commands

Run from the repository root (Release build and format are checked in CI):

```bash
dotnet format Elsie.sln --verify-no-changes --no-restore
dotnet build Elsie.sln -c Release --no-restore
dotnet test Elsie.sln -c Release --no-build -m:1
```

Build the docs site (also writes `llms.txt` / `llms-full.txt` to `site/` and the repo root):

```bash
dotnet run --project tools/Elsie.DocsGen -c Release --no-build -- --output site
```

In an Elsie app folder:

```bash
dotnet restore
dotnet build
dotnet test
elsie dev                 # dotnet watch + Development environment
elsie dev --no-watch      # run once
elsie routes              # print route table without opening a socket
elsie routes --json       # machine-readable routes
elsie new HelloApp        # scaffold minimal template (--api for API template)
elsie skill               # copy skill to ./.claude/skills/elsie (--force to overwrite)
```

## Docs and API reference

- Guide: `docs/guide/index.md` then `docs/guide/getting-started.md`, `routing-and-handlers.md`, `views-and-templates.md`, `data-and-migrations.md`, `security.md`, `testing.md`, `deploy-to-production.md`, and the other guide pages.
- Reference docs: `docs/` (for example `docs/auth.md`, `docs/cli.md`, `docs/mcp.md`, `docs/anti-patterns.md`, `docs/minimal-apis-migration.md`).
- Generated API reference: build the docs site and open `site/api/index.html`; source XML docs live in the assemblies.
- Plain-text context: `llms.txt` (short index) and `llms-full.txt` (all docs + API index) at the repo/site root.
- MCP server: `elsie-mcp` (tools `elsie_search_docs`, `elsie_get_doc`, `elsie_search_api`, `elsie_get_api`, `elsie_scaffold`, `elsie_route_examples`; config in `docs/mcp.md`). Run `elsie-mcp --print-config` for the exact JSON.
- Agent skill: `skills/elsie/SKILL.md`; install with `elsie skill`.

## Common mistakes and the correct code

| Mistake (ASP.NET) | Correct Elsie |
|---|---|
| `public class HomeController : Controller` with `[HttpGet("/")]` | `public sealed class HomeModule : ElsieModule { public HomeModule() { Get("/", () => "Hello"); } }` |
| `public IActionResult Get()` + `return Ok(value);` | Return `value` / `ElsieResults.Ok(value)` / `ElsieResult.NoContent()`; handler return type is `string`, a record, or `IElsieResult` |
| `WebApplication.CreateBuilder(args).Services.AddControllers()` | `ElsieApp.Create(args).Module<AppModule>().Services(...).Run()` |
| `app.MapControllers(); app.Run();` | `ElsieWeb.Run<AppModule>(args);` or `.Module<AppModule>().Run()` |
| `builder.Services.AddScoped<ICart, Cart>()` injected into a controller/module ctor | `CartModule(ICartStore store)` with a singleton, or `(Guid id, [FromServices] ICart cart) => ...` |
| `app.UseAuthentication(); app.UseAuthorization(); [Authorize]` | `s.AddElsieAuth(...)` and module `Use(ElsieAuthGates.RequireAuthenticated())` |
| `return Problem(statusCode: 400, detail: "...")` | `return ElsieResults.Problem(400, "Bad Request", "...");` or `return ctx.Problem(409, detail: "...");` |
| `builder.Services.AddRazorPages(); return View(model);` | `s.AddElsieViews(...)` and `ctx.ViewAsync("home", model, cancellationToken: ct)` with `Views/home.liquid` |
| `new WebApplicationFactory<Program>().CreateClient()` | `ElsieTestHost.Create(s => s.AddElsieModule<HelloModule>())` or `ElsieInMemoryHost.Create(...)` |
| `[FromBody] Todo todo` (ASP.NET) + `IActionResult` | `(Todo body) => ...` or `([FromBody] Todo body) => ...` and `ElsieResults.Created(...)` |
| `IServiceCollection`/`WebApplication` middleware `UseRouting()`/`UseEndpoints()` | Single `ElsieApp` pipeline: `.Use(...)` plus modules; routes come from modules/groups |
| `AddDbContext<AppDb>(...)` / EF unless already used | `s.AddElsieDataSqlite(connectionString)` + `ctx.Db()` + parameterized SQL / `ElsieMigrationRunner` |

Use the docs and `elsie-mcp` tools to confirm any signature instead of guessing. When an API is unfamiliar, call `elsie_search_api` / `elsie_get_api` or read the matching `docs/` page.
