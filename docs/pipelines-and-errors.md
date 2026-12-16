# Pipelines and errors

Elsie routes requests through a single **middleware pipeline** (`Elsie.Middleware`).
The legacy `Before` / `After` / `OnError` / `MapException` hooks are removed.

## Order

```text
app middleware pre  → module middleware pre → handler → module middleware post → app middleware post
```

Components run in registration order; pre-logic is FIFO, post-logic (after `await next`) is LIFO.
Short-circuit by setting `ElsieContext.Result` and returning without calling `next` — outer
middleware still runs its post-logic.

Application-wide:

```csharp
.Services(s => s.AddElsieMiddleware(p =>
{
    p.Use(ctx =>
    {
        ctx.Response.Headers["X-Request-Id"] = Guid.NewGuid().ToString("n");
        return null; // continue
    });
    p.Use((ctx, result) =>
    {
        ctx.Response.Headers["X-App"] = "1";
        return result;
    });
}))
```

Or directly on the app:

```csharp
var app = ElsieApp.Create()
    .Use(async (ctx, next) => { ctx.Response.Headers["X-App"] = "1"; await next(ctx); })
    .Module<MyModule>();
```

Module-level: `Use(...)` in the module ctor (runs for that module's routes only).

## Auth gates (before-style middleware)

Core header gates:

```csharp
Use(ElsieAuth.RequireApiKey("secret"));
```

Package gates (`Elsie.Auth`):

```csharp
Use(ElsieAuthGates.RequireAuthenticated());
```

## Exceptions

The terminal `ElsieExceptionHandlerMiddleware` (registered automatically as the outermost app
middleware) maps exceptions. `ElsieRequestException` becomes a problem result; anything else goes
to `ElsieOptions.ExceptionHandler`. The default handler returns a safe 500 RFC 9457 Problem Details
response in Production (`Internal Server Error`, no stack trace or exception message).

### Development diagnostics page

In **Development**, the default handler renders a self-contained HTML diagnostics page instead:
exception type/message with the inner-exception chain, full stack trace with Elsie frames
highlighted, file/line and cached source snippets when source files are available, request
method/path/query/headers (cookie, authorization, API-key/token/secret names redacted), matched
route/handler/endpoint name, and request id. Everything is HTML-encoded; inline CSS supports dark
and light via `prefers-color-scheme` with no external requests or scripts.

```csharp
// Fluent host (Development is explicit; Create defaults to Production)
ElsieApp.Create(args).EnvironmentName("Development").Module<App>().Run();

// Disable the rich page and return plain Problem Details in Development
builder.Services.AddElsieDevErrorPage(o => o.Enabled = false);
// or
app.DevErrorPage(o => o.Enabled = false);
```

The page is **never** rendered in Production, even if `ShowExceptionDetails` is set. Early failures
before routing (for example a principal attacher exception or a request-factory failure) also render
the diagnostics page in Development using the request data and request id known at that point.
Source snippet reads are cached; missing or unreadable source files degrade to plain stack text.
See [development.md](development.md) for the page contents, startup block and request log details.

Set `ExceptionHandler = null` to rethrow to the host pipeline.

Typed mapping is expressed as middleware:

```csharp
.Services(s => s.AddElsieMiddleware(p =>
{
    p.Use(async (ctx, next) =>
    {
        try
        {
            await next(ctx);
        }
        catch (KeyNotFoundException ex)
        {
            ctx.Result = ElsieResult.NotFound(ex.Message);
        }
        catch (ArgumentException ex)
        {
            ctx.Result = ElsieResult.BadRequest(ex.Message);
        }
    });
}))
```

Module-scoped mapping uses the same pattern inside the module ctor.

## See also

- [middleware.md](middleware.md)
- [auth.md](auth.md)
- [results.md](results.md)
