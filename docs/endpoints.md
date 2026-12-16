# Endpoints (handlers, mapping, groups)

Elsie has one handler model. Any lambda or method group can be a handler, on the host app, on a
route group, or in an `ElsieModule`. The same parameter binder and return mapper runs everywhere.

## The shortest handler

```csharp
using Elsie;
using Elsie.Web;
using static Elsie.ElsieResults;

var app = ElsieApp.Create(args);
app.Get("/", () => "hello");
app.MapGet("/users/{id:int}", (int id, [FromServices] IUserStore db) => db.Find(id) is { } user ? Ok(user) : NotFound()).Named("getUser");
app.Post("/users", (CreateUser body, [FromServices] IUserStore db) => CreatedAt("getUser", new { id = db.Add(body).Id }, body));
app.Run();
```

- `app.Get/Post/Put/Patch/Delete/Head/Options` accept a bound delegate and return `ElsieApp`, so
  calls chain. `MapGet/MapPost/...` return a `RouteBuilder` when you want to configure metadata
  (`Named`, `Produces`, `WithSummary`, `RequireAuthorization`, ...).
- `using static Elsie.ElsieResults;` turns `ElsieResults.Ok(x)` into `Ok(x)`. The templates add
  this `global using` for you.

## Modules

`ElsieModule` keeps working, and its verbs now accept delegates too:

```csharp
public sealed class NotesModule : ElsieModule
{
    public NotesModule(INoteStore store)
    {
        var notes = Group("/api/notes").RequireAuthorization();
        notes.Get("/", (ClaimsPrincipal user) => store.ListFor(user.Identity!.Name!));
        notes.Post("/", (CreateNote body, ClaimsPrincipal user) =>
            Created(store.Add(user.Identity!.Name!, body.Title)));
        notes.Get("/{id:guid}", (Guid id) =>
            store.Find(id) is { } note ? Ok(note) : NotFound()).Named("getNote");
    }
}
```

`Group(prefix)` returns an `ElsieModuleGroup`: routes registered on it keep the module's middleware
and inherit the group's prefix and conventions (`WithTags`, `RequireAuthorization`, `AllowAnonymous`,
`RequireCors`, `RequireRateLimiting`, `WithFilter`, `AddEndpointFilter`, `WithMetadata`). The older
`Group(prefix, () => { ... })` and `Path(prefix)` forms still work.

## Parameter binding

| Parameter | Binding |
|-----------|---------|
| `ElsieContext`, `ElsieRequest`, `ElsieResponse`, `CancellationToken`, `IServiceProvider` | supplied by the framework |
| `ClaimsPrincipal` | the request principal (`ElsiePrincipal`) |
| `[FromServices]` / `[ElsieService]` | request-scoped DI |
| `[FromRoute]`, `[FromRoute("name")]` | route value |
| `[FromQuery]`, `[FromHeader]`, `[FromCookie]` | query string / header / cookie (arrays bind from repeated query keys) |
| `[FromBody]` | JSON body, or form fields for urlencoded/multipart |
| `[FromForm]` / `[FromForm("field")]` | form field, or a form POCO |
| `[AsParameters]` | a record/class filled flat from route and query values by name |
| `ElsieFormFile` / `IReadOnlyList<ElsieFormFile>` | multipart file part by parameter name (temp files are cleaned up after the handler completes) |
| simple types (`int`, `string`, `Guid`, `DateTime`, enums, ...) | route value when the template names the parameter, otherwise the query string |
| complex types (POCO/record) | JSON body when the method can carry one, otherwise a query object (needs a parameterless constructor) |

Missing required values, conversion failures and invalid JSON produce `application/problem+json`
(400) or 415 responses instead of exceptions. `ElsieOptions.MaxBindBodySize` still caps bodies.
If an `IElsieValidator<T>` is registered (`Elsie.Validation`), bound bodies, `[AsParameters]`
objects and query objects are validated automatically and failures return a 400 validation problem.

## Return values

| Return | Response |
|--------|----------|
| `ElsieResult` | used as-is |
| `IElsieResult` (`ElsieResults.*`) | executed against the request (app JSON options, problem `instance`/`traceId`, `UrlFor` links) |
| `string` | `text/plain` 200 |
| POCO / record | JSON 200 |
| `null` | 204 (or whatever the context already holds) |
| `Task` / `ValueTask` / `Task<T>` / `ValueTask<T>` | awaited first |

`ElsieResults.CreatedAt("routeName", routeValues, body)` sets `Location` from a named route;
`ElsieResults.RedirectTo("routeName", routeValues)` redirects to one.

## Groups, filters and metadata (minimal API style)

```csharp
var api = app.Group("/api")
    .WithTags("Api")
    .RequireAuthorization("api")
    .AddEndpointFilter(new TimingFilter());

api.Get("/ping", () => "pong");
api.MapGet("/orders/{id:guid}", (Guid id) => Ok(id))
   .WithName("GetOrder")
   .Produces<Order>(200)
   .AllowAnonymous();
```

- `Group` is an alias for `MapGroup`. Group conventions (prefix, filters, metadata) are copied into
  child groups and applied to endpoints mapped afterwards.
- `IElsieEndpointFilter` runs around the handler. Call `next(context)` to continue, return a value
  (or `ElsieResults.*`) to short-circuit, or inspect/rewrite the handler's result. Filters run
  innermost-last; exceptions still reach the application exception handler.
- Metadata is read back with `RouteDescriptor.GetMetadata<T>()` or `GetMetadataOfType<T>()`, and is
  available to middleware via `ElsieContext.Endpoint`. Built-in metadata:
  `ElsieAuthorizationRequirements`, `ElsieAllowAnonymousMetadata`, `ElsieCorsMetadata`,
  `ElsieRateLimitingMetadata`, `ElsieEndpointDisplayNameMetadata`.

## API versioning

```csharp
.Services(s => s.AddElsieApiVersioning(o =>
{
    o.HeaderName = "X-Api-Version";   // default
    o.QueryParameter = "api-version"; // default
    o.DefaultVersion = "1.0";
}));

Get("/orders", (ElsieContext ctx) => Ok(new { version = ctx.ApiVersion() }))
    .WithApiVersion("1.0", "2.0");
```

The middleware resolves the version from the header, then the query parameter, then the default.
An unsupported version returns **400** problem+json with `api-supported-versions` and
`Vary: X-Api-Version`; a resolved version is echoed in `api-version`. `RequireVersion = true`
rejects requests without a version. `WithApiVersion(...)` works on endpoints, route groups and
`ElsieModuleGroup`; `ctx.ApiVersion()` returns the resolved value.

## API keys

```csharp
.Services(s => s.AddElsieApiKeyAuth(o =>
{
    o.HeaderName = "X-Api-Key";
    o.AddKey("key-one", "billing", "read", "write");
}));

Get("/admin", (ElsieContext ctx) => Ok(new { key = ctx.ApiKeyName(), scopes = ctx.ApiKeyScopes() }))
    .RequireApiKey();
```

Keys are compared in constant time; a missing or wrong key returns **401** problem+json with
`WWW-Authenticate: ApiKey realm="…"`. `RequireApiKey()` works on endpoints, groups and
`ElsieModuleGroup`; `RequireForAll = true` protects every endpoint, and `AllowAnonymous()` opts an
endpoint out.

## Web links (RFC 8288)

```csharp
return ElsieResult.Json(page)
    .WithLink("/page/2", "next", title: "Next page")
    .WithLinks(new ElsieLink("/page/1", "prev"));

var links = ElsieLinks.Parse(response.Headers["Link"]);
```

`ElsieLinks.Format`/`Parse` round-trip `Link` headers; `WithLink`/`WithLinks` append values without
replacing existing links.

## OpenAPI

Mapping endpoints infers OpenAPI metadata: a body parameter becomes the request schema and a
complex return type becomes the 200 response schema. `Accepts`/`Produces`/`WithTags`/`WithName`/
`WithSummary` still override or extend inference. Handlers that return `ElsieResult` or
`IElsieResult` declare their responses explicitly with `Produces<T>(statusCode)`.

## Migration from the old module style

Nothing was removed. The old `Get(template, ctx => ElsieResult...)`, `Post(template, async (ctx, ct) => ...)`
and `Group(prefix, () => { ... })` forms still compile. The new delegate overloads are chosen when
the lambda takes bound parameters or returns something other than `ElsieResult`.
