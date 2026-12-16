# Elsie completion checklist

Run through this before saying the work is done.

## Correctness

- [ ] The project references Elsie packages only (plus Microsoft.Extensions.DependencyInjection when needed); no `Microsoft.AspNetCore.*`, no third-party web framework.
- [ ] No controllers, `[HttpGet]`/`[ApiController]`, `Startup.cs`, `WebApplication.CreateBuilder`, `IActionResult`, or `Results.*`.
- [ ] App setup uses `ElsieWeb.Run<T>(args)` or `ElsieApp.Create(args)...Run()`.
- [ ] Routes are declared in `ElsieModule` constructors (or `ElsieApp`/groups) with Elsie route templates and constraints.
- [ ] Handlers return strings/objects or `ElsieResult`/`ElsieResults` values; errors use Problem Details.
- [ ] Modules are singletons; request-scoped services are resolved via `[FromServices]`, `ctx.Services`, or handler parameters, not module constructors.
- [ ] JSON uses `System.Text.Json` and `ctx.BindJsonAsync<T>` / `ctx.Json` / `ElsieResults`; no Newtonsoft.Json.
- [ ] Forms use `BindFormAsync<T>` with antiforgery token handling; validation errors return Problem Details.
- [ ] Views use `Elsie.Views` (`.liquid`) when requested; no Razor or `.cshtml`.
- [ ] Data uses `Elsie.Data` (`ctx.Db()`, parameterized SQL, migrations) when requested; no string-concatenated SQL.
- [ ] Auth uses `AddElsieAuth` / `ElsieAuthGates` / `ElsieAuth` and secure production settings; no ASP.NET Identity.
- [ ] Background jobs use `.BackgroundJobs(...)` and `IElsieJobScheduler`; queue-full results are handled.
- [ ] Tests use `ElsieInMemoryHost` or `ElsieTestHost` with `AddElsieModule<T>()`; no `WebApplicationFactory`.

## Verification

- [ ] `dotnet build` passes with 0 warnings and 0 errors.
- [ ] `dotnet test` passes (if the project has tests).
- [ ] `elsie routes` lists the expected routes (or `elsie routes --json` parses).
- [ ] `elsie dev` starts the app locally when a runtime check is needed; stop it afterwards.
- [ ] No secrets, keys, or connection strings are hardcoded for production.
- [ ] Docs/config updated if behavior or setup changed.
- [ ] Changed files are limited to the task; no stray build output committed.
