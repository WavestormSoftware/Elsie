# Routing and handlers

## What you will learn

- Put routes in an `ElsieModule` or map them directly on the app.
- Use route parameters, constraints, and groups.
- Bind route values, query strings, and JSON bodies to handler parameters.
- Return plain values, objects, or explicit results.
- Add middleware around handlers.

## Modules and a complete app

A module is a singleton class that registers routes in its constructor. The following app is
complete: it stores todos in memory, exposes a JSON API, and returns proper results.

```csharp
using System.Collections.Concurrent;
using Elsie;
using Elsie.Web;
using Microsoft.Extensions.DependencyInjection;

ElsieApp.Create(args)
    .Configure(o => o.ScanEntryAssembly = false)
    .Module<TodosModule>()
    .Services(s => s.AddSingleton<ITodoStore, InMemoryTodoStore>())
    .Run();

public sealed record Todo(Guid Id, string Title, bool Done);

public sealed record CreateTodo(string Title);

public interface ITodoStore
{
    IReadOnlyList<Todo> List(string? q);
    Todo? Find(Guid id);
    Todo Add(string title);
}

public sealed class InMemoryTodoStore : ITodoStore
{
    private readonly ConcurrentDictionary<Guid, Todo> _items = new();

    public IReadOnlyList<Todo> List(string? q) =>
        _items.Values
            .Where(t => q is null || t.Title.Contains(q, StringComparison.OrdinalIgnoreCase))
            .OrderBy(t => t.Title, StringComparer.OrdinalIgnoreCase)
            .ToArray();

    public Todo? Find(Guid id) => _items.TryGetValue(id, out var todo) ? todo : null;

    public Todo Add(string title)
    {
        var todo = new Todo(Guid.NewGuid(), title, Done: false);
        _items[todo.Id] = todo;
        return todo;
    }
}

public sealed class TodosModule : ElsieModule
{
    public TodosModule(ITodoStore store)
    {
        Path("/api");
        var todos = Group("/todos").WithTags("todos");

        todos.Get("/", (string? q) => store.List(q)).Named("listTodos");

        todos.Get("/{id:guid}", (Guid id) =>
            store.Find(id) is { } todo
                ? ElsieResults.Ok(todo)
                : ElsieResults.Problem(404, "Not Found", "Todo not found."))
            .Named("getTodo");

        todos.Post("/", (CreateTodo body) =>
        {
            var title = body.Title?.Trim();
            if (string.IsNullOrWhiteSpace(title))
            {
                return ElsieResults.Problem(400, "Bad Request", "Title is required.");
            }

            var created = store.Add(title);
            return ElsieResults.CreatedAt("getTodo", new { id = created.Id }, created);
        });
    }
}
```

`Path("/api")` prefixes every route registered after it. `Group("/todos")` returns an
`ElsieModuleGroup` that adds a prefix and carries endpoint conventions such as `.WithTags(...)`.
`ElsieResults` holds lazy result factories that use the app's JSON options; `ElsieResult` holds
direct helpers such as `NotFound(detail)` and `BadRequest(detail)`.

Modules are **singletons**. Do not inject request-scoped services into a module constructor. Inject
singletons or stateless services, and resolve scoped services from `ctx.Services` or with a
`[FromServices]` handler parameter.

## Route templates and matching

Templates support the same syntax in modules, groups, and `app.Get` / `app.MapGet`:

| Template | Meaning |
|----------|---------|
| `/todos/{id}` | Required parameter |
| `/todos/{id?}` | Optional parameter |
| `/todos/{page=1}` | Default value |
| `/todos/{id:int}` | Constrained parameter |
| `/files/{*path}` | Catch-all (last segment only) |

Built-in constraints are `int`, `long`, `guid`, `bool`, `alpha`, `datetime`, `decimal`, `double`,
`minlength(n)`, `maxlength(n)`, `length(n|min,max)`, `min(n)`, `max(n)`, `range(a,b)`, and
`regex(...)`.

Per segment, matching prefers **static > constrained > parameter > catch-all**. Startup fails on
an unknown constraint, duplicate parameter name, invalid catch-all placement, ambiguous routes, or
duplicate route names. A wrong verb on a known path returns **405** with an `Allow` header. A path
with no route returns **404**. `HEAD` maps to `GET` by default (`ElsieOptions.ImplicitHead`).

Generate links from named routes:

```csharp
public sealed class RedirectsModule : ElsieModule
{
    public RedirectsModule()
    {
        Get("/todos/{id:guid}", () => ElsieResult.NoContent()).Named("getTodo");

        Get("/todos/{id:guid}/go", (Guid id, ElsieContext ctx) =>
            ElsieResult.Redirect(ctx.UrlFor("getTodo", new { id })));
    }
}
```

## Handler binding

Any lambda or method group can be a handler. The binder fills parameters by type and attributes:

| Parameter | Source |
|-----------|--------|
| `ElsieContext`, `ElsieRequest`, `ElsieResponse`, `CancellationToken`, `IServiceProvider` | Framework |
| `ClaimsPrincipal` | Request principal |
| `[FromServices]` | Request-scoped DI |
| `[FromRoute]`, `[FromQuery]`, `[FromHeader]`, `[FromCookie]` | Request values |
| `[FromBody]` | JSON body, or form fields |
| `[FromForm]`, `ElsieFormFile`, `IReadOnlyList<ElsieFormFile>` | Form values and files |
| `[AsParameters]` | Object filled flat from route and query values |
| Simple types (`int`, `string`, `Guid`, `DateTime`, enums, ...) | Route value if the template names the parameter, otherwise query string |
| Complex types (POCO or record) | JSON body when the method can carry one, otherwise query object |

Binding failures return `application/problem+json` (**400**) or **415** instead of throwing. Body
reads are capped by `ElsieOptions.MaxBindBodySize`.

Return values are mapped automatically:

| Return | Response |
|--------|----------|
| `string` | `text/plain` 200 |
| POCO or record | JSON 200 |
| `null` | 204 |
| `ElsieResult` / `IElsieResult` | Used as-is |
| `Task`, `ValueTask`, `Task<T>`, `ValueTask<T>` | Awaited first |

## Mapping endpoints on the app

The host supports minimal-API style handlers and groups too:

```csharp
using Elsie;
using Elsie.Endpoints;
using Elsie.Web;
using Microsoft.Extensions.DependencyInjection;

var app = ElsieApp.Create(args)
    .Services(s => s.AddSingleton<IUserStore, InMemoryUserStore>());
app.Get("/", () => "hello");
app.MapGet("/users/{id:int}", ([FromServices] IUserStore db, int id) =>
        db.Find(id) is { } user
            ? ElsieResults.Ok(user)
            : ElsieResults.NotFound())
    .Named("getUser")
    .Produces<User>(200);
app.MapPost("/users", ([FromServices] IUserStore db, CreateUser body) =>
    ElsieResults.CreatedAt("getUser", new { id = db.Add(body).Id }, body));

var api = app.Group("/api")
    .WithTags("Api")
    .AddEndpointFilter(new TimingFilter());

api.MapGet("/orders/{id:guid}", (Guid id) => ElsieResults.Ok(new Order(id)))
    .Named("GetOrder")
    .Produces<Order>(200);

app.Run();

public sealed record User(int Id, string Name);
public sealed record CreateUser(string Name);
public sealed record Order(Guid Id);
public interface IUserStore
{
    User? Find(int id);
    User Add(CreateUser body);
}

public sealed class InMemoryUserStore : IUserStore
{
    private readonly Dictionary<int, User> _users = new() { [1] = new User(1, "Ada") };
    private int _nextId = 2;

    public User? Find(int id) => _users.GetValueOrDefault(id);

    public User Add(CreateUser body)
    {
        var user = new User(_nextId++, body.Name);
        _users[user.Id] = user;
        return user;
    }
}

public sealed class TimingFilter : IElsieEndpointFilter
{
    public async ValueTask<object?> InvokeAsync(
        ElsieEndpointFilterContext context,
        ElsieEndpointFilterDelegate next)
    {
        var stopwatch = System.Diagnostics.Stopwatch.StartNew();
        var result = await next(context);
        context.Context.Response.Headers["X-Elapsed-Ms"] =
            stopwatch.ElapsedMilliseconds.ToString(System.Globalization.CultureInfo.InvariantCulture);
        return result;
    }
}
```

An `IElsieEndpointFilter` runs around the handler. Call `await next(context)` to continue, return a
value to short-circuit, or inspect and rewrite the result. Filters run innermost-last; exceptions
still reach the application exception handler.

## Middleware

Elsie has one ordered middleware pipeline. App-wide middleware runs for every request; module
middleware runs only for that module's routes.

```csharp
ElsieApp.Create(args)
    .Use(async (ctx, next) =>
    {
        ctx.Response.Headers["X-App"] = "1";       // pre: FIFO
        await next(ctx);
        ctx.Response.Headers["X-App-Post"] = "1"; // post: LIFO
    })
    .Use<RequestLoggingMiddleware>()
    .Module<TodosModule>()
    .Run();
```

Module-scoped middleware works the same way:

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

Short-circuit a request by setting `ctx.Result` and not calling `next`, or return from a gate.
Unhandled exceptions reach `ElsieOptions.ExceptionHandler`, which by default returns a safe **500**
Problem Details response. See [pipelines-and-errors.md](../pipelines-and-errors.md) and
[middleware.md](../middleware.md) for the full model.

## Next

Continue to [Views and templates](views-and-templates.md). Reference pages:
[modules.md](../modules.md), [routing.md](../routing.md), [endpoints.md](../endpoints.md),
[binding.md](../binding.md), and [results.md](../results.md).
