# Elsie — Copilot instructions

Read [`AGENTS.md`](../AGENTS.md) first; it is the source of truth for this repository.

Elsie is a standalone .NET 10 HTTP module framework, not ASP.NET. Do not generate controllers, `[HttpGet]`, `Startup.cs`, `WebApplication.CreateBuilder`, `IActionResult`, or `Microsoft.AspNetCore.*` references.

- Routes and handlers go in `ElsieModule` constructors (or `ElsieApp`/groups); handlers bind parameters by name/type and return strings, records, or `ElsieResult`/`ElsieResults`.
- App setup: `ElsieWeb.Run<TModule>(args)` or `ElsieApp.Create(args)...Run()`.
- Verify changes with `dotnet build Elsie.sln -c Release --no-restore` and `dotnet test Elsie.sln -c Release --no-build -m:1`; see `AGENTS.md` for app commands and the project layout.
