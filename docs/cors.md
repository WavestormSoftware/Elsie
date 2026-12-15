# CORS

Package **`Elsie.Cors`**. CORS is a single middleware (`ElsieCorsMiddleware`): it handles OPTIONS
preflight (short-circuit 204 + allow headers) and applies `Access-Control-Allow-*` headers to
actual responses on the way back out. The legacy `IElsieRequestFilter` preflight + ACAO
after-hook wiring is removed.

## Setup

```csharp
ElsieApp.Create(args)
    .Module<ApiModule>()
    .Services(s =>
    {
        s.AddElsieCors(o =>
        {
            o.AddDefaultPolicy(p => p
                .AllowOrigins("http://localhost:5173")
                .AllowMethods("GET", "POST", "PUT", "PATCH", "DELETE", "OPTIONS")
                .AllowHeaders("Content-Type", "Authorization")
                .AllowCredentials()
                .SetPreflightMaxAge(TimeSpan.FromMinutes(10)));
        });
    })
    .Run();
```

`AddElsieCors` registers the middleware into the app pipeline. Fluent: `.Cors(o => …)` via
`ElsieCorsAppExtensions`.

## Per-endpoint policy

Attach a policy to one route or a whole group. `RequireCors` and its shorthand `Cors` work on
`RouteBuilder`, route groups, `ElsieApp` and `ElsieModuleGroup`:

```csharp
Get("/admin", () => "x").Cors("tight");

var api = Group("/api").Cors("web");
api.Get("/notes", (INoteStore s) => s.All());
// options.AddPolicy("tight", p => p.AllowOrigin("https://admin.example"));
```

Policy lookup order: endpoint metadata (`RequireCors`/`Cors`) → route item (`WithCors`) →
default policy. An unknown policy name falls back to the default policy. `WithCors("name")` on a
`RouteBuilder` still works and is read after endpoint metadata.

## Behavior

| Request | Behavior |
|---------|----------|
| Preflight `OPTIONS` + `Origin` + `Access-Control-Request-Method` | Middleware short-circuits with 204 + CORS headers (or empty 204 if denied). Adds `Vary: Origin`, `Vary: Access-Control-Request-Method`, `Vary: Access-Control-Request-Headers` |
| Actual request with `Origin` | Middleware adds ACAO on the matched endpoint's policy (or default), plus `Vary: Origin` when the policy depends on the origin |
| 404 / 405 / 500 with `Origin` | CORS headers are applied to the error response too (the middleware runs outside the exception handler) |

Existing `Vary` values (for example `Accept-Encoding` or `Accept-Language`) are kept; CORS only
appends the tokens it needs.

## See also

- [hosting-and-aot.md](hosting-and-aot.md)
- [modules.md](modules.md)
- [middleware.md](middleware.md)
