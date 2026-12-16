# Routing and handlers

Elsie routes are registered in `ElsieModule` constructors, on a module group, or on `ElsieApp`. Never use controllers or ASP.NET route attributes.

## Module and app

```csharp
using Elsie;
using Elsie.Web;
using Microsoft.Extensions.DependencyInjection;

ElsieApp.Create(args)
    .Configure(o => o.ScanEntryAssembly = false)
    .Module<ApiModule>()
    .Services(s => s.AddSingleton<IStore, MemoryStore>())
    .Run();

public sealed class ApiModule : ElsieModule
{
    private readonly IStore _store;

    public ApiModule(IStore store)
    {
        _store = store;
        var api = Group("/api").WithTags("api");

        api.Get("/items/{id:int}", (int id) =>
            _store.Find(id) is { } item
                ? ElsieResults.Ok(item)
                : ElsieResults.Problem(404, "Not Found", "Item not found."))
            .Named("getItem");

        api.Post("/items", (ItemInput body) =>
        {
            if (string.IsNullOrWhiteSpace(body.Name))
            {
                return ElsieResults.Problem(400, "Bad Request", "Name is required.");
            }

            var item = _store.Add(body.Name);
            return ElsieResults.CreatedAt("getItem", new { id = item.Id }, item);
        });
    }
}
```

`Get`, `Post`, `Put`, `Patch`, and `Delete` accept a route pattern and a `Delegate`. `Path("/prefix")` applies to later routes in the module; `Group("/prefix")` returns an `ElsieModuleGroup` with the same route methods plus fluent metadata.

## Templates and constraints

| Template | Meaning |
|----------|---------|
| `/items/{id}` | Required parameter |
| `/items/{id?}` | Optional parameter |
| `/items/{page=1}` | Default value |
| `/items/{id:int}` | Constrained parameter |
| `/files/{*path}` | Catch-all (last segment only) |

Constraints: `int`, `long`, `guid`, `bool`, `alpha`, `datetime`, `decimal`, `double`, `minlength(n)`, `maxlength(n)`, `length(n|min,max)`, `min(n)`, `max(n)`, `range(a,b)`, `regex(...)`.

## Binding

Handler parameters are bound by name from route values, query string, headers, cookies, body, form, or DI:

```csharp
Get("/search", (string? q, int page = 1) => new { q, page });

Get("/users/{id:guid}", (Guid id, [FromQuery] string? fields) => new { id, fields });

Post("/users", ([FromBody] CreateUser body) => ElsieResults.Created(body));

Post("/upload", async (ElsieContext ctx, CancellationToken ct, ElsieFormFile file) =>
{
    await using var stream = file.OpenReadStream();
    return ElsieResults.Ok(new { file.FileName, file.Length });
});

Get("/scoped", ([FromServices] IClock clock) => new { now = clock.UtcNow });
```

Use `[FromRoute]`, `[FromQuery]`, `[FromHeader]`, `[FromCookie]`, `[FromBody]`, `[FromForm]`, and `[FromServices]` from the `Elsie` namespace when inference is ambiguous. Use `BindJsonAsync<T>` or `BindFormAsync<T>` when you want to return binding errors yourself:

```csharp
Post("/orders", async (ElsieContext ctx, CancellationToken ct) =>
{
    var bind = await ctx.BindJsonAsync<CreateOrder>(ct);
    if (!bind.IsSuccess) return bind.Error!;
    return ElsieResults.Ok(bind.Value!);
});
```

## Results

- Return a string or object directly; Elsie negotiates content (`text/plain`, JSON, etc.).
- Use `ElsieResults` for app-configured JSON helpers: `Ok`, `Created`, `CreatedAt`, `NoContent`, `Problem`, `Json`, `Text`, `Html`, `Redirect`, etc.
- Use `ElsieResult` for direct helpers: `ElsieResult.NotFound(detail)`, `ElsieResult.BadRequest(detail)`, `ElsieResult.Redirect("/path")`, `ElsieResult.Html(...)`, `ElsieResult.ValidationProblem(errors)`.
- Add headers with `.WithHeader("Location", "/items/1")` on a result.
- `ctx.Problem(409, detail: "...", extensions: ...)` returns Problem Details; `ctx.Json(value, statusCode)` serializes with the context options.

## Middleware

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

Module-scoped gate:

```csharp
public sealed class AdminModule : ElsieModule
{
    public AdminModule()
    {
        Path("/admin");
        Use((Func<ElsieContext, ElsieResult?>)(ctx =>
        {
            if (ctx.Request.GetHeader("X-Admin-Key") != "secret")
            {
                ctx.Result = ElsieResult.Unauthorized("Admin key required.");
            }
            return null;
        }));
        Get("/ping", () => "pong");
    }
}
```

## Named routes and links

```csharp
Get("/items/{id:int}", (int id) => ElsieResults.RedirectTo("getItem", new { id })).Named("getItem");
```

Use `ctx.UrlFor("getItem", new { id })` inside handlers to generate the URL.

## Project layout and commands

```
HelloApp/
  HelloApp.csproj
  Program.cs
  Modules/        (optional)
  Views/          (Elsie.Views .liquid templates)
  wwwroot/        (static files, if configured)
```

Commands: `dotnet build`, `dotnet test`, `elsie dev`, `elsie routes`, `elsie routes --json`.
