# Modules

Routes live on **`ElsieModule`** subclasses (singletons).

## Registration

```csharp
// One module
ElsieApp.Run<App>(args);

// Explicit modules
ElsieApp.Create(args)
    .Configure(o => o.ScanEntryAssembly = false)
    .Module<HomeModule>()
    .Module<ApiModule>()
    .Run();

// Or DI
.Services(s => s.AddElsieModule<ApiModule>());
```

| API | Use |
|-----|-----|
| `ElsieApp.Run<TModule>(args)` | Build host, register `TModule`, run |
| `.Module<T>()` / `AddElsieModule<T>()` | Explicit registration (prefer in tests) |
| `AddElsie()` / `.Configure(...)` | Core services + `ElsieOptions` |
| `ScanEntryAssembly` | Default **true** for apps; tests set **false** |

## Defining routes

```csharp
public sealed class TodosModule : ElsieModule
{
    public TodosModule(ITodoStore store)
    {
        Path("/api");
        Use(ElsieAuth.RequireApiKey("secret", onlyMutatingMethods: true));

        var todos = Group("/todos").WithTags("todos");

        todos.Get("/", (string? q) => store.List(q));
        todos.Get("/{id:guid}", (Guid id) => store.Get(id)).Named("getTodo");
        todos.Post("/", (CreateTodo body) => ElsieResults.Created(store.Add(body.Title)));
    }
}
```

- `Path` / `Group` compose prefixes  
- `Use(...)` adds module-scoped middleware (gates, transforms, full middleware)  
- Handlers: bound delegates (`(Guid id) => ...`, `(CreateTodo body) => ...`) or `ctx => ...` for full control  
- Ctor DI for singletons; `[FromServices]` / `ctx.GetRequiredService<T>()` for scoped services  

## See also

- [routing.md](routing.md)
- [pipelines-and-errors.md](pipelines-and-errors.md)
- [getting-started.md](getting-started.md)
