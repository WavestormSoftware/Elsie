# Binding

In endpoint and module delegate handlers, parameters bind automatically (see
[endpoints.md](endpoints.md)): route values, query strings, headers, cookies, JSON/form bodies,
multipart files, `[AsParameters]` objects, services and `ClaimsPrincipal`. The helpers below are
still available on `ElsieContext` when you write `ctx => ...` handlers by hand.

## Route / query

```csharp
ctx.Route<int>("id");
ctx.RouteOrDefault("name");
ctx.RequireRoute("id", out Guid id, out var error);
ctx.Query<bool>("shout");
ctx.QueryOrDefault("q");
ctx.TryQuery<bool>("done", out var done);
ctx.BindQuery<SearchQuery>();
```

## JSON

```csharp
var bind = await ctx.BindJsonAsync<CreateTodo>(ct);
if (!bind.IsSuccess) return bind.Error!; // 400 / 415 problem+json
var body = bind.Value!;
```

Honors `ElsieOptions.MaxBindBodySize`. Prefer `ctx.Json(...)` when using app `JsonSerializerOptions` / source-gen.

Body reads go through **`Request.BufferBodyAsync`** once; later bind/antiforgery calls reuse the buffer (no double-read of the raw stream).

## Form urlencoded + multipart fields

```csharp
var form = await ctx.BindFormAsync<LoginForm>(ct);
```

Supports:

- `application/x-www-form-urlencoded`
- `multipart/form-data` (field values; file parts skipped for POCO binding)

```csharp
public sealed class LoginForm
{
    public string Email { get; set; } = "";
    public string Password { get; set; } = "";
}
```

## Multipart files

```csharp
var form = await ctx.ReadFormAsync(ct);
if (!form.IsSuccess) return form.Error!;

var title = form.Value!.Get("title");           // fields
var file = form.Value.GetFile("file");          // ElsieFormFile?
// or:
var files = await ctx.ReadFormFilesAsync(ct);   // all files
await using var stream = file!.OpenReadStream();
```

`ElsieFormCollection` exposes `Get`/`GetField` (first text value), `GetFiles` (all files for a
field), `GetFile` (first file or null), `Fields`, and `Files`. `ElsieFormFile` exposes `Name`,
`FileName`, `ContentType`, `Length`, `OpenReadStream()`, `ToArray()`, `Memory` and
`IsFileBacked`.

Limits (all on `ElsieOptions`):

- `MaxBindBodySize` (default **4 MiB**) — total form/urlencoded body; also capped by
  `MaxRequestBodyBytes` at the server.
- `MaxFormFileBytes` (default **20 MiB**) — single multipart file part.
- `MaxFormFiles` (default **20**) — number of multipart file parts.
- `MultipartMemoryThresholdBytes` (default **1 MiB**) — file parts at or below stay in memory;
  larger parts spill to a temp file under `Path.GetTempPath()`.

Forms use bounded reads and return Problem Details on failure: **413** for body/file/count
limits and **400** for malformed multipart (missing boundary, missing closing boundary,
malformed part headers, missing field name); `ReadFormAsync` returns **415** for a non-form
content type. Spilled temp files are deleted when the `ElsieFormFile` / `ElsieFormCollection` is
disposed (`IAsyncDisposable` supported), and earlier temp files are cleaned up if a later part
fails to parse. Always dispose forms after use. Field parts remain in memory (bounded by
`MaxBindBodySize`). Bound `ElsieFormFile` parameters are disposed by the endpoint factory after
the handler returns.

## Validation (optional package)

```bash
dotnet add package Elsie.Validation
```

```csharp
s.AddElsieDataAnnotationsValidation();

var bind = await ctx.BindJsonAsync<CreateTodo>(ct);
if (!bind.IsSuccess) return bind.Error!;
if (ctx.ValidateWithDataAnnotations(bind.Value!) is { } invalid)
    return invalid; // 400 validation problem
```

## See also

- [results.md](results.md)
- [auth.md](auth.md) — antiforgery shares the buffered body with form bind
- [testing.md](testing.md) — multipart client helper
