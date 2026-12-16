# Getting started

Elsie is a Sinatra-style HTTP module framework for **.NET 10** (net10.0-only). Define routes in modules, return results, run on Elsie’s own lightweight host.

## Install

```bash
dotnet add package Elsie              # host + Elsie.Core (0.6.0-beta.1)
# optional:
dotnet add package Elsie.Auth
dotnet add package Elsie.Cors
dotnet add package Elsie.Views
dotnet add package Elsie.Validation   # DataAnnotations adapter
dotnet add package Elsie.Testing      # for *your* app tests (hosts + asserts)
```

`Elsie` is the **HTTP host package** (`src/Elsie`, assembly `Elsie.Web.dll`): `ElsieApp`, server, static files, OpenAPI. It depends on **`Elsie.Core`** so one install is enough. Former package id **`Elsie.Web`** is retired — use **`Elsie`**.

Templates:

```bash
dotnet new install Elsie.Templates
dotnet new elsie -n HelloApp
dotnet new elsie-api -n TodosApi
```

Or install the CLI: `dotnet tool install -g Elsie.Cli`, then `elsie new HelloApp`, `elsie dev`, and `elsie routes`. See [cli.md](cli.md).

## Minimal app

```csharp
using Elsie;
using Elsie.Web;

ElsieApp.Run<App>(args);

public sealed class App : ElsieModule
{
    public App()
    {
        Get("/", () => "Hello, Elsie!");
        Get("/hello/{name}", (string name) => $"Hello {name}!");
    }
}
```

```bash
dotnet run
# GET /           → Hello, Elsie!
# GET /hello/Ada  → Hello Ada!
```

`ElsieWeb.Run<T>(args)` is an equivalent one-liner wrapper.

## Fluent host

```csharp
ElsieApp.Create(args)
    .Module<TodosModule>()
    .Services(s => s.AddSingleton<ITodoStore, TodoStore>())
    .Configure(o => o.ScanEntryAssembly = false)
    .Listen("http://127.0.0.1:5000")
    .Logging(loggerFactory)          // optional ILoggerFactory
    .Compression()                   // optional gzip/br
    .OpenApi(o =>
    {
        o.Info.Title = "My API";
        o.UiPath = "/scalar";
    })
    .StaticFiles(s =>
    {
        s.Root = "wwwroot";
        s.RequestPath = "/assets";
    })
    .Run();
```

| API | Use |
|-----|-----|
| `ElsieApp.Run<T>(args)` | Smallest host |
| `ElsieApp.Create(args)` | Fluent builder |
| `.Module<T>()` | Register a module |
| `.Services(...)` | MS.DI registrations |
| `.Configure(...)` | `ElsieOptions` |
| `.Listen(...)` | Bind URLs (default `http://127.0.0.1:5000`) |
| `.ContentRoot(...)` | Resolve views/static relative to a root |
| `.Logging` / `.Compression` / `.Server` | Observability, gzip/br, limits |
| `.OpenApi` / `.StaticFiles` | Host features |

Modules are **singletons**. Inject singleton-safe services in the ctor; resolve request-scoped services with `ctx.GetRequiredService<T>()` / `ctx.Services`.

## Samples

See [`samples/README.md`](../samples/README.md) — copy a folder and `dotnet run`.

```bash
dotnet run --project samples/Elsie.Sample.HelloWorld
```

## Next

- [modules.md](modules.md) — routing in modules  
- [hosting-and-aot.md](hosting-and-aot.md) — TLS, HTTP/2, WebSockets, limits  
- [production-checklist.md](production-checklist.md) — deploy gates  
- [testing.md](testing.md) — in-memory and loopback hosts  
- [auth.md](auth.md) — cookies, JWT, antiforgery  
