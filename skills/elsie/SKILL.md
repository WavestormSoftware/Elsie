---
name: elsie
description: Build, test, and deploy Elsie .NET 10 HTTP apps. Use when creating or changing an Elsie project, writing modules, handlers, views, forms, sessions, data access, auth, background jobs, or tests, and when avoiding ASP.NET code by mistake.
---

# Elsie skill

Use this skill whenever a project uses **Elsie** (packages `Elsie`, `Elsie.Core`, `Elsie.Auth`, `Elsie.Views`, `Elsie.Data`, `Elsie.Testing`, or the `elsie` CLI). Elsie is a standalone .NET 10 HTTP module framework. **It is not ASP.NET** and has no Kestrel, controllers, `[HttpGet]`, `Startup.cs`, or `IActionResult`.

## When to use this skill

- You are asked to create an Elsie app, module, route, handler, result, middleware, view, form, session, data layer, background job, auth gate, or test.
- You need to know the exact Elsie API instead of guessing ASP.NET equivalents.
- You must verify an Elsie change with `dotnet build`, `dotnet test`, `elsie dev`, or `elsie routes`.
- The project folder has an Elsie `.csproj` (`<PackageReference Include="Elsie" ... />`) or `ElsieModule` classes.

## Instructions

### 1. Non-negotiable rules

1. Never add ASP.NET packages or namespaces (`Microsoft.AspNetCore.*`). Elsie uses `Microsoft.Extensions.DependencyInjection` only.
2. Never write controllers, `[ApiController]`, `[HttpGet]`, `[HttpPost]`, `ControllerBase`, `Startup.cs`, `WebApplication.CreateBuilder`, `IActionResult`, `OkObjectResult`, or `Results.*`.
3. Routes live in `ElsieModule` constructors (`Get`, `Post`, `Put`, `Patch`, `Delete`, `Path`, `Group`, `Use`) or directly on `ElsieApp` / a group / `RouteBuilder`.
4. App setup uses `ElsieWeb.Run<TModule>(args)` for the smallest app, or `ElsieApp.Create(args)...Run()` for services, middleware, options, and multiple modules.
5. Return plain strings, POCOs/records, or explicit `ElsieResult` values. For JSON with app options use `ElsieResults.*`; for direct helpers use `ElsieResult.*` (for example `ElsieResult.Redirect`, `ElsieResult.Html`, `ElsieResult.NotFound`).
6. Modules are **singletons**. Inject singletons in the module constructor. Do not inject request-scoped services into a module constructor; use `[FromServices]` handler parameters or `ctx.Services` / `ctx.RequestServices`.
7. Handler parameter types come from Elsie binding: route/query/header/cookie values by name, JSON bodies as records, `[FromBody]`, `[FromForm]`, `[FromRoute]`, `[FromQuery]`, `[FromHeader]`, `[FromCookie]`, `[FromServices]`, `ElsieContext`, `CancellationToken`, `HttpContext`-free Elsie types.
8. Middleware uses `Use(async (ctx, next) => { ... await next(); ... })` or `Use((Func<ElsieContext, ElsieResult?>)...)`; short-circuit by setting `ctx.Result` or returning a result.
9. Views are Fluid/Liquid templates (`.liquid`) with `AddElsieViews(...)` and `ctx.ViewAsync("name", model, ...)`; no Razor, `.cshtml`, or `Views/Shared` conventions.
10. Static files are enabled on the host with `.StaticFiles(o => ...)`; do not assume ASP.NET `wwwroot` middleware or `UseStaticFiles`.
11. Auth uses `AddElsieAuth`, `ElsieAuthGates`, `ElsieAuth`, `ElsiePasswordHasher`, and `ctx.SignInCookieAsync` / `ctx.SignOutAsync` / `ctx.GetUser()`; no ASP.NET Identity or `[Authorize]`.
12. Data uses `Elsie.Data` / `Elsie.Data.Sqlite` (`AddElsieDataSqlite`, `ElsieDb`, `ElsieMigrationRunner`, `ctx.Db()`); no Entity Framework unless the project already uses it.
13. Tests use `ElsieInMemoryHost` for fast handler tests and `ElsieTestHost` for real loopback HTTP; never `WebApplicationFactory` or ASP.NET `TestServer`.
14. Background jobs use `.BackgroundJobs(...)`, `ElsieBackgroundQueue`, `IElsieJobScheduler`; no Hangfire/Quartz unless already present.
15. Keep the JSON stack on `System.Text.Json` (`ctx.Json`, `ElsieResults.Ok`, `ctx.BindJsonAsync<T>`); do not add Newtonsoft.Json.

### 2. Minimal project shape

`HelloApp.csproj`:

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFramework>net10.0</TargetFramework>
    <Nullable>enable</Nullable>
    <ImplicitUsings>enable</ImplicitUsings>
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Include="Elsie" Version="0.6.0-beta.1" />
  </ItemGroup>
</Project>
```

`Program.cs` — smallest working app:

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

For a fuller app use the fluent host:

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

`ElsieApp.Create` defaults to **Production**; set `DOTNET_ENVIRONMENT=Development` or `.EnvironmentName("Development")` while developing or when `AllowInsecureDevelopmentKey` is needed.

### 3. Modules, routes, handlers, and results

```csharp
using System.Collections.Concurrent;
using Elsie;
using Elsie.Web;

public sealed record Todo(Guid Id, string Title, bool Done);
public sealed record CreateTodo(string Title);

public sealed class TodosModule : ElsieModule
{
    private readonly ConcurrentDictionary<Guid, Todo> _todos = new();

    public TodosModule()
    {
        var todos = Group("/todos").WithTags("todos");

        todos.Get("/", (string? q) => _todos.Values
            .Where(t => q is null || t.Title.Contains(q, StringComparison.OrdinalIgnoreCase))
            .ToArray());

        todos.Get("/{id:guid}", (Guid id) =>
            _todos.TryGetValue(id, out var todo)
                ? ElsieResults.Ok(todo)
                : ElsieResults.Problem(404, "Not Found", "Todo not found."))
            .Named("getTodo");

        todos.Post("/", (CreateTodo body) =>
        {
            if (string.IsNullOrWhiteSpace(body.Title))
            {
                return ElsieResults.Problem(400, "Bad Request", "Title is required.");
            }

            var todo = new Todo(Guid.NewGuid(), body.Title.Trim(), false);
            _todos[todo.Id] = todo;
            return ElsieResults.CreatedAt("getTodo", new { id = todo.Id }, todo);
        });
    }
}
```

- Route templates: `/todos/{id}`, `{id?}`, `{page=1}`, `{id:int}`, `{id:guid}`, `{*path}`. Constraints include `int`, `long`, `guid`, `bool`, `alpha`, `datetime`, `decimal`, `double`, `minlength(n)`, `maxlength(n)`, `length(...)`, `min(n)`, `max(n)`, `range(a,b)`, `regex(...)`.
- Add metadata fluently: `.Named("routeName")`, `.WithSummary("...")`, `.WithTags("todos")`, `.WithDescription("...")`.
- Return `ElsieResult` / `ElsieResults` helpers, plain strings, records, or anonymous objects. Errors should be Problem Details (`ElsieResults.Problem(...)`, `ctx.Problem(...)`, `ElsieResult.ValidationProblem(...)`).
- Bind JSON explicitly when you need validation errors:
  `var bind = await ctx.BindJsonAsync<CreateTodo>(ct); if (!bind.IsSuccess) return bind.Error!;`
- Link with `ctx.UrlFor("getTodo", new { id })` (named route link generation).

### 4. Middleware

```csharp
ElsieApp.Create(args)
    .Configure(o => o.ScanEntryAssembly = false)
    .Use(async (ctx, next) =>
    {
        ctx.Response.Headers["X-Request-Id"] = Guid.NewGuid().ToString("N");
        await next();
    })
    .Module<AppModule>()
    .Run();
```

Module middleware: `Use((Func<ElsieContext, ElsieResult?>)(ctx => ...))` or `Use(async (ctx, next) => ...)`. Short-circuit by setting `ctx.Result` or returning a result without calling `next`.

### 5. Forms and antiforgery

Add `Elsie.Validation` and `Elsie.Auth` when using validation/antiforgery. Register `s.AddElsieAntiforgery()` and (for DataAnnotations) `s.AddElsieDataAnnotationsValidation()`; production needs a signing key or cookie ticket key.

```csharp
public sealed record SignupForm(string Email);

public sealed class SignupModule : ElsieModule
{
    public SignupModule()
    {
        Get("/signup", (ElsieContext ctx) =>
        {
            var token = ctx.GetAntiforgeryToken();
            return ElsieResult.Html($"""
                <form method="post" action="/signup">
                  <input type="hidden" name="__RequestVerificationToken" value="{token}" />
                  <input name="Email" type="email" />
                  <button type="submit">Sign up</button>
                </form>
                """);
        });

        Post("/signup", async (ElsieContext ctx, CancellationToken ct) =>
        {
            var bind = await ctx.BindFormAsync<SignupForm>(ct);
            if (!bind.IsSuccess)
            {
                return bind.Error!;
            }

            if (ctx.ValidateWithDataAnnotations(bind.Value!) is { } invalid)
            {
                return invalid;
            }

            return ElsieResult.Redirect("/welcome");
        });
    }
}
```

JavaScript clients send the token in the `X-CSRF-TOKEN` header.

### 6. Views

Add `Elsie.Views`; put `Views/_Layout.liquid` and `Views/home.liquid` next to the project.

```csharp
using Elsie;
using Elsie.Views;
using Elsie.Web;
using Microsoft.Extensions.DependencyInjection;

ElsieApp.Create(args)
    .ContentRoot(contentRoot)
    .Configure(o => o.ScanEntryAssembly = false)
    .Services(s => s.AddElsieViews(o =>
    {
        o.ContentRoot = contentRoot;
        o.ReloadOnChange = true;
    }))
    .Module<HomeModule>()
    .Run();

public sealed class HomeModule : ElsieModule
{
    public HomeModule()
    {
        Get("/", (ElsieContext ctx, CancellationToken ct) =>
            ctx.ViewAsync("home", new { Title = "Elsie", Name = "world" }, cancellationToken: ct));
    }
}
```

`Views/_Layout.liquid` uses `{% renderbody %}`; page template starts with `{% layout "_Layout" %}` and `{{ Title }}`. See `references/views.md`.

### 7. Sessions and flash

Add `Elsie.Auth` / `Elsie.Web` as needed; register `s.AddElsieSession(o => { ... })`, then use `ctx.Session()`.

```csharp
var app = ElsieApp.Create(args)
    .Configure(o => o.ScanEntryAssembly = false)
    .Services(s => s.AddElsieSession(o =>
    {
        o.CookieName = "elsie.session";
        o.IdleTimeout = TimeSpan.FromMinutes(20);
        o.SlidingExpiration = true;
        o.Secure = true; // false only for plain-HTTP local development
    }))
    .Module<CartModule>();
app.Run();

public sealed class CartModule : ElsieModule
{
    public CartModule()
    {
        Post("/cart/add", (string item, ElsieContext ctx) =>
        {
            var session = ctx.Session();
            var cart = session.Get<List<string>>("cart") ?? [];
            cart.Add(item);
            session.Set("cart", cart);
            return ElsieResults.Ok(new { cart, count = cart.Count });
        });

        Get("/cart", (ElsieContext ctx) =>
            ElsieResults.Ok(ctx.Session().Get<List<string>>("cart") ?? []));
    }
}
```

Session methods: `Get<T>`, `Set<T>`, `Remove`, `Clear`, `SetFlash<T>`, `GetFlash<T>` (read and remove), `PeekFlash<T>`, `HasFlash`, `RegenerateId()` after sign-in, `Abandon()` on sign-out.

### 8. Data and migrations

Packages: `Elsie.Data` and `Elsie.Data.Sqlite` (SQLite provider). Register with `s.AddElsieDataSqlite(connectionString, ...)`; access in handlers with `ctx.Db()`.

```csharp
using Elsie;
using Elsie.Data;
using Elsie.Data.Sqlite;
using Elsie.Web;
using Microsoft.Extensions.DependencyInjection;

const string ConnectionString = "Data Source=notes.db";

var startupOptions = new ElsieDataOptions().UseSqlite(ConnectionString);
await using (var migrationDb = new ElsieDb(new ElsieDbConnectionFactory(startupOptions), startupOptions))
{
    await new ElsieMigrationRunner(migrationDb).RunAsync(
    [
        new ElsieSqlMigration(
            "001_create_notes",
            "CREATE TABLE notes (id INTEGER PRIMARY KEY AUTOINCREMENT, title TEXT NOT NULL)"),
    ]);
}

ElsieApp.Create(args)
    .Configure(o => o.ScanEntryAssembly = false)
    .Services(s => s.AddElsieDataSqlite(ConnectionString))
    .Module<NotesModule>()
    .Run();

public sealed record Note(long Id, string Title);

public sealed class NotesModule : ElsieModule
{
    public NotesModule()
    {
        Get("/notes", async (ElsieContext ctx, CancellationToken ct) =>
            ElsieResults.Ok(await ctx.Db().QueryAsync<Note>(
                "SELECT id, title FROM notes ORDER BY id", ct)));

        Post("/notes", async (string title, ElsieContext ctx, CancellationToken ct) =>
        {
            var db = ctx.Db();
            await db.ExecuteAsync(
                "INSERT INTO notes (title) VALUES (@title)",
                new { title },
                ct);
            var id = await db.ExecuteScalarAsync<long>("SELECT last_insert_rowid()", ct);
            return ElsieResults.Created(new Note(id, title), $"/notes/{id}");
        });
    }
}
```

Use parameterized SQL (`@name` with an anonymous object), `QueryAsync<T>`, `QueryFirstAsync<T>`, `ExecuteAsync`, `ExecuteScalarAsync<T>`, and transactions via `ctx.Db()` / `ElsieDb` APIs. Never concatenate user input into SQL.

### 9. Background jobs

Background jobs are in `Elsie.Core`, wired by the `Elsie` host package.

```csharp
using Elsie;
using Elsie.Jobs;
using Elsie.Web;
using Microsoft.Extensions.DependencyInjection;

ElsieApp.Create(args)
    .Configure(o => o.ScanEntryAssembly = false)
    .BackgroundJobs(o =>
    {
        o.Capacity = 2048;
        o.WorkerCount = 4;
    })
    .Services(s =>
    {
        s.AddSingleton<IEmailSender, ConsoleEmailSender>();
        s.AddSingleton<IElsieJobScheduler>(sp => sp.GetRequiredService<ElsieBackgroundQueue>());
    })
    .Module<SignupModule>()
    .Run();

public interface IEmailSender
{
    Task SendWelcomeAsync(string email, CancellationToken cancellationToken);
}

public sealed class ConsoleEmailSender : IEmailSender
{
    public Task SendWelcomeAsync(string email, CancellationToken cancellationToken)
    {
        Console.WriteLine($"[email] welcome {email}");
        return Task.CompletedTask;
    }
}

public sealed class SignupModule : ElsieModule
{
    public SignupModule(IElsieJobScheduler scheduler)
    {
        scheduler.ScheduleRecurring("cleanup", TimeSpan.FromHours(1), async (services, ct) =>
        {
            var mailer = services.GetRequiredService<IEmailSender>();
            await mailer.SendWelcomeAsync("hourly cleanup check", ct);
        });

        scheduler.ScheduleCron("nightly", "0 2 * * *", async (services, ct) =>
        {
            var mailer = services.GetRequiredService<IEmailSender>();
            await mailer.SendWelcomeAsync("nightly digest", ct);
        });

        Post("/signup", (string email) =>
        {
            var queued = scheduler.Enqueue("welcome", async (services, ct) =>
            {
                var mailer = services.GetRequiredService<IEmailSender>();
                await mailer.SendWelcomeAsync(email, ct);
            });
            return queued ? ElsieResults.Accepted() : ElsieResults.Problem(503, "Service Unavailable", "Job queue is full.");
        });
    }
}
```

Each job gets its own DI scope. Check the enqueue return value when the queue may be full.

### 10. Security and auth

Packages: `Elsie.Auth` for cookie/JWT auth, password hashing, antiforgery, security headers, HSTS. Core `ElsieAuth` has header/API key gates.

```csharp
using Elsie;
using Elsie.Auth;
using Elsie.Web;
using Microsoft.Extensions.DependencyInjection;

var isDevelopment = string.Equals(
    Environment.GetEnvironmentVariable("DOTNET_ENVIRONMENT") ?? "Development",
    "Development",
    StringComparison.OrdinalIgnoreCase);

ElsieApp.Create(args)
    .EnvironmentName(isDevelopment ? "Development" : "Production")
    .Configure(o => o.ScanEntryAssembly = false)
    .Services(s =>
    {
        s.AddElsieAuth(o =>
        {
            o.Cookie = new ElsieCookieAuthOptions
            {
                CookieName = "elsie-auth",
                HttpOnly = true,
                Secure = !isDevelopment,
                SameSite = ElsieSameSite.Lax,
                SlidingExpiration = true,
            };
            var key = Environment.GetEnvironmentVariable("ELSIE_TICKET_KEY");
            if (!string.IsNullOrWhiteSpace(key))
            {
                o.Cookie.TicketKeyFromString(key);
            }
            else if (isDevelopment)
            {
                o.Cookie.AllowInsecureDevelopmentKey = true; // Development only
            }
        });
        s.AddSingleton<ElsiePasswordHasher>();
        s.AddElsieSecurityHeaders();
        s.AddElsieHsts();
    })
    .Module<ProfileModule>()
    .Run();

public sealed class ProfileModule : ElsieModule
{
    public ProfileModule()
    {
        Use(ElsieAuthGates.RequireAuthenticated());
        Get("/me", (ElsieContext ctx) => ElsieResults.Ok(new
        {
            name = ctx.GetUser().Identity?.Name,
            authenticated = ctx.GetUser().Identity?.IsAuthenticated == true,
        }));
    }
}
```

Sign in with `await ctx.SignInCookieAsync(email, roles: ["user"])`, sign out with `await ctx.SignOutAsync()`. Gates: `ElsieAuthGates.RequireAuthenticated()`, `RequireRole("admin")`, `RequireClaim(...)`, `RequirePolicy("name")`; core gates: `ElsieAuth.RequireApiKey(...)`, `ElsieAuth.RequireHeader(...)`, `ElsieAuth.RequireBearer(...)`. Never use `AllowInsecureDevelopmentKey` or `Secure = false` in production.

### 11. Testing

Packages: `Elsie` + `Elsie.Testing` (+ xUnit or NUnit). Use `ElsieInMemoryHost` for handlers/routing/results and `ElsieTestHost` for real HTTP/cookies.

```csharp
using Elsie;
using Elsie.Testing;
using Microsoft.Extensions.DependencyInjection;

public sealed class HelloModule : ElsieModule
{
    public HelloModule()
    {
        Get("/hello/{name}", (string name) => ElsieResults.Ok(new { message = $"Hello {name}" }));
    }
}

public sealed class HelloTests
{
    [Fact]
    public async Task InMemoryHost_Returns_Greeting()
    {
        await using var host = ElsieInMemoryHost.Create(services =>
        {
            services.AddElsieModule<HelloModule>();
        });

        var response = await host.GetAsync("/hello/ada");

        Assert.Equal(200, response.StatusCode);
        Assert.Contains("Hello ada", response.ReadAsString());
    }

    [Fact]
    public async Task LoopbackHost_Binds_Json_Body()
    {
        await using var host = ElsieTestHost.Create(services =>
        {
            services.AddElsieModule<HelloModule>();
        });

        var response = await host.GetAsync("/hello/ada");
        response.AssertStatus(200);
    }
}
```

Both test hosts disable entry-assembly scanning; register modules explicitly with `AddElsieModule<T>()`. `ElsieInMemoryHost` validates DI scopes per request. Use `response.AssertStatus(...)`, `await response.AssertJsonAsync<T>()`, `host.PostJsonAsync(...)`, `host.GetAsync(...)`.

### 12. Production and deploy

- Publish: `dotnet publish -c Release -o publish` (framework-dependent) or `dotnet publish -c Release -r linux-x64 --self-contained true -o publish`.
- Run on loopback behind TLS-terminating nginx/Caddy: `.Listen("http://127.0.0.1:5000")`, `.Server(o => { o.UseForwardedHeaders = true; ... })`, `.Compression()`, `.UseRequestDeadline(TimeSpan.FromSeconds(30))`, health checks, guarded metrics.
- Set `DOTNET_ENVIRONMENT=Production`, provide `ELSIE_TICKET_KEY` and other secrets from the environment/secret store, use HTTPS or a trusted reverse proxy, and apply migrations once per deployment (not concurrently).
- Commands from an app folder: `dotnet restore`, `dotnet build`, `dotnet test`, `elsie dev`, `elsie dev --no-watch`, `elsie routes`, `elsie routes --json`.
- `elsie new HelloApp` scaffolds a minimal app; `elsie new TodosApi --api` scaffolds the API template; `elsie skill` copies this skill folder to `./.claude/skills/elsie`.

### 13. Before you finish

Follow [checklist.md](checklist.md). Also read the focused references when working in those areas:

- [Routing and handlers](references/routing.md)
- [Views](references/views.md)
- [Data](references/data.md)
- [Security](references/security.md)
- [Testing](references/testing.md)
- [Deploy](references/deploy.md)

If this skill folder is available without the repository, you still have everything needed above: do not invent Elsie APIs. When unsure of a signature, check the installed package's XML docs or run the MCP tools (`elsie_search_api`, `elsie_get_api`, `elsie_search_docs`).
