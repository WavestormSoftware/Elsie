# Elsie — Claude instructions

Read [AGENTS.md](AGENTS.md) first. It is the source of truth for Elsie rules, layout, commands, and the API map.

Before reading anything else, remember:

1. Elsie is a standalone .NET 10 HTTP module framework — **not ASP.NET**. Never write controllers, `[HttpGet]`, `Startup.cs`, `WebApplication.CreateBuilder`, or `IActionResult`.
2. Handlers live in singleton `ElsieModule` constructors (or `ElsieApp`/groups), bind by parameter name/type/Elsie attributes, and return strings, records, or `ElsieResult`/`ElsieResults` values. App setup is `ElsieWeb.Run<T>(args)` or `ElsieApp.Create(args)...Run()`.
3. Check `AGENTS.md` for commands (`dotnet build`, `dotnet test`, `elsie dev`, `elsie routes`) and use `docs/guide/`, `docs/`, `llms-full.txt`, or the `elsie-mcp` server for exact APIs.
