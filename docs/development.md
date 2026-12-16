# Development experience

Elsie keeps the Development experience focused: a self-contained diagnostics page for unhandled
exceptions, a compact startup block, and one aligned completion line per request. Production keeps
generic RFC 9457 Problem Details responses and never renders exception details.

## Development error page

Set the environment explicitly when using the fluent host:

```csharp
ElsieApp.Create(args)
    .EnvironmentName("Development")
    .Module<App>()
    .Run();
```

`elsie dev` sets `DOTNET_ENVIRONMENT=Development` by default. Generic Host (`UseElsie`) uses its
`IHostEnvironment`, so `DOTNET_ENVIRONMENT=Development` works there as well. Standalone
`ElsieApp.Create` defaults to `Production`.

In Development, an unhandled exception that reaches the end of the middleware pipeline renders an
HTML 500 page with:

- exception type and message, plus the full inner-exception chain;
- the stack trace, with Elsie framework frames highlighted;
- file and line for source-backed frames, and a few source lines around the failing line when the
  file is readable (source reads are cached; missing or unreadable files fall back to plain text);
- request method, path, query string, protocol/remote IP, all headers (cookie, authorization,
  API-key, token, secret, password and similar names are shown as `[redacted]`), and the request id;
- the matched route and handler, and the endpoint name when one is set.

Every value from the request or exception is HTML-encoded. The page is self-contained: inline CSS,
no external requests, and no scripts. Light and dark themes follow `prefers-color-scheme`.

The same diagnostics page is used for failures that happen before routing or outside the normal
pipeline (for example a principal attacher throwing, a custom `ExceptionHandler = null`, or a
request-factory failure). Those pages show whatever request data and request id are known at that
point, and say when no route has matched yet.

### Disable the page

Return plain RFC 9457 Problem Details instead:

```csharp
// Fluent host
ElsieApp.Create(args)
    .EnvironmentName("Development")
    .DevErrorPage(o => o.Enabled = false);

// Services / Generic Host
builder.Services.AddElsieDevErrorPage(o => o.Enabled = false);

// Or via ElsieOptions
.Configure(o => o.DevErrorPage.Enabled = false)
```

In Production the page is never rendered, even if `ShowExceptionDetails` is set explicitly. The
Production response stays the generic 500 Problem Details without exception details.

## Startup block

When the host binds its listeners it prints a short block in this order:

```text
MyApp 1.2.0
Environment: Development
Listening on http://127.0.0.1:5000/
Routes: 3 (GET 2, POST 1)
Ready in 9 ms
```

- The first line is the entry assembly name and informational version.
- `Listening on ...` lines are the actual bound URLs (including ephemeral ports and Unix sockets).
- Route summary is the total plus counts by method. With `--verbose` or
  `Elsie:Server:Startup:VerboseRoutes=true`, the full aligned route table follows the summary.
- `Ready in N ms` is the time taken to bind the listeners.
- Served over plain HTTP in **Production**, an additional warning line is printed:
  `Warning: serving plain HTTP in Production. Configure HTTPS before exposing this app.`
- With no routes registered, the summary shows `Routes: 0` and a warning line says
  `Warning: no routes are registered.`

Turn the block off with:

```csharp
.Startup(o => o.Enabled = false)
// or
.Server(o => o.Startup.Enabled = false)
// or configuration
// Elsie:Server:Startup:Enabled = false
```

`Logging:LogLevel` / `LogLevel` configuration is respected: setting the Elsie/default level to
`Warning` or `None` quiets informational startup lines, and `None` silences the warnings and request
lines too. There are no duplicate `Listening on` lines from the server internals, and the host does
not emit framework warning noise during startup.

## Request completion lines

Each request prints exactly one completion line (method, route/path, status, duration):

```text
GET     /users/{id}                        200     1.2 ms
POST    /missing                           404     0.4 ms
GET     /boom                              500    12.8 ms
```

Status codes are color-coded by class when writing to an interactive terminal (2xx green,
3xx cyan, 4xx yellow, 5xx red; disabled when output is redirected or `NO_COLOR` is set). Error
requests print the completion line only once; unhandled exceptions do not produce a second access
line.

Structured request logging (`ILogger` category `Elsie.Request`) still emits the same fields and
scope described in [observability.md](observability.md); the console line is aligned and colored by
the host. See `.Server(o => o.RequestLog...)` for level thresholds, slow-request warnings and the
opt-in query/header fields (sensitive headers remain redacted).

## See also

- [pipelines-and-errors.md](pipelines-and-errors.md)
- [observability.md](observability.md)
- [production.md](production.md)
- [CLI `elsie dev`](cli.md)
