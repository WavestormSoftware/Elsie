using System.Collections.Concurrent;
using System.Security.Claims;
using Elsie;
using Elsie.Auth;
using Elsie.Web;
using Microsoft.Extensions.DependencyInjection;

// Elsie API template — CRUD + cookie auth + CSRF + OpenAPI
//   GET  /                  catalog
//   GET  /csrf              antiforgery cookie + token (send as X-CSRF-TOKEN)
//   POST /login             { "user":"ada", "password":"pass" } + X-CSRF-TOKEN
//   POST /logout            + X-CSRF-TOKEN
//   GET  /api/todos         requires auth
//   POST /api/todos         requires auth + X-CSRF-TOKEN
//   GET  /openapi.json

var environment = System.Environment.GetEnvironmentVariable("DOTNET_ENVIRONMENT")
    ?? System.Environment.GetEnvironmentVariable("ELSIE_ENVIRONMENT")
    ?? "Development";
var ticketSecret = System.Environment.GetEnvironmentVariable("ELSIE_TICKET_KEY");

ElsieApp.Create(args)
    .EnvironmentName(environment)
    .Configure(o => o.ScanEntryAssembly = false)
    .Module<PublicModule>()
    .Module<TodosModule>()
    .Services(s =>
    {
        s.AddSingleton<ITodoStore, InMemoryTodoStore>();
        s.AddElsieAuth(o =>
        {
            o.Cookie = new ElsieCookieAuthOptions
            {
                CookieName = "elsie-auth",
                HttpOnly = true,
                SlidingExpiration = true,
                SameSite = ElsieSameSite.Lax
            };
            if (string.IsNullOrWhiteSpace(ticketSecret))
            {
                // Development only: Production startup rejects the dev key.
                // Set ELSIE_TICKET_KEY (≥ 16 chars) in production.
                o.Cookie.AllowInsecureDevelopmentKey = true;
            }
            else
            {
                o.Cookie.TicketKeyFromString(ticketSecret);
            }
        });
        s.AddElsieAntiforgery(); // enforces CSRF globally by default
        s.AddElsieHsts();
    })
    .OpenApi(o =>
    {
        o.Info.Title = "ElsieApi";
        o.Info.Description = "CRUD + cookie auth sample from dotnet new elsie-api";
        o.UiPath = "/scalar";
    })
    .Run();

sealed record Todo(Guid Id, string Title, bool Done);
sealed record CreateTodo(string Title);
sealed record LoginBody(string User, string Password);

interface ITodoStore
{
    IReadOnlyList<Todo> List();
    Todo Add(string title);
}

sealed class InMemoryTodoStore : ITodoStore
{
    private readonly ConcurrentDictionary<Guid, Todo> _items = new();

    public IReadOnlyList<Todo> List() =>
        _items.Values.OrderBy(t => t.Title, StringComparer.OrdinalIgnoreCase).ToArray();

    public Todo Add(string title)
    {
        var todo = new Todo(Guid.NewGuid(), title, Done: false);
        _items[todo.Id] = todo;
        return todo;
    }
}

sealed class PublicModule : ElsieModule
{
    public PublicModule()
    {
        Get("/", () => new
        {
            name = "ElsieApi",
            links = new
            {
                csrf = "/csrf",
                login = "/login",
                todos = "/api/todos",
                openapi = "/openapi.json",
                scalar = "/scalar"
            },
            demo = new
            {
                user = "ada",
                password = "pass",
                note = "GET /csrf then send header X-CSRF-TOKEN on POST /login, /logout, and POST /api/todos"
            }
        });

        Get("/csrf", (ElsieContext ctx) =>
        {
            var token = ctx.GetAntiforgeryToken();
            return new { token, header = "X-CSRF-TOKEN" };
        });

        Post("/login", async (LoginBody body, ElsieContext ctx) =>
        {
            if (body.User != "ada" || body.Password != "pass")
            {
                return ElsieResult.Unauthorized("Invalid credentials.");
            }

            await ctx.SignInCookieAsync(body.User, roles: ["user"]);
            return ElsieResult.NoContent();
        });

        Post("/logout", async (ElsieContext ctx) =>
        {
            await ctx.SignOutAsync();
            return ElsieResult.NoContent();
        });
    }
}

sealed class TodosModule : ElsieModule
{
    public TodosModule(ITodoStore store)
    {
        Path("/api");
        Use(ElsieAuthGates.RequireAuthenticated());

        var todos = Group("/todos").WithTags("todos");

        todos.Get("/", (ClaimsPrincipal user) => new
        {
            user = user.Identity?.Name,
            items = store.List()
        }).WithSummary("List todos");

        todos.Post("/", (CreateTodo body, ElsieContext ctx) =>
        {
            var title = body.Title?.Trim();
            if (string.IsNullOrWhiteSpace(title))
            {
                return ElsieResult.BadRequest("Title is required.");
            }

            var created = store.Add(title);
            return ElsieResult.Json(created, statusCode: 201)
                .WithHeader("Location", $"/api/todos/{created.Id}");
        }).Produces<Todo>(201);
    }
}
