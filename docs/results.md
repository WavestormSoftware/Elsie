# Results

Handlers return **`ElsieResult`**. The host materializes via `ElsieHttpResponse.FromDispatch`.

## Factories

```csharp
ElsieResult.Text("ok")
ElsieResult.Html("<p>hi</p>")
ElsieResult.Json(payload, statusCode: 201)   // framework JSON defaults
ctx.Json(payload)                            // app JsonSerializerOptions
ElsieResult.Created("/items/1", body)
ElsieResult.Accepted()
ElsieResult.File(bytes, "application/pdf", downloadName: "a.pdf")
ElsieResults.File("reports/q3.pdf")             // disk file: ETag, Last-Modified, ranges, 304/416
ElsieResult.Redirect("/elsewhere")           // 302; 307/308 helpers also
ElsieResult.NoContent()
ElsieResult.NotModified()
ElsieResult.Problem(400, "Bad Request", detail)
ElsieResult.ValidationProblem(errors)
ElsieResults.Negotiate(
    ("application/json", ctx => ctx.Json(item)),
    ("text/plain", _ => ElsieResult.Text(item.Name)))
ElsieResult.ServerSentEvents(async (w, ct) => await w.WriteEventAsync("tick", "1", ct))
ElsieResult.WebSocket(async (ws, ct) => { /* … */ })
```

| API | JSON options |
|-----|----------------|
| `ElsieResult.Json(...)` | `ElsieJson.DefaultOptions` unless `options:` passed |
| `ctx.Json(...)` | App options from `.Configure(o => o.JsonSerializerOptions = …)` |

## Problem details (RFC 9457)

Every built-in error (400, 404, 405 + `Allow`, 406, 408, 413, 415, 417, 431, 500, 501, 429, …)
is returned as `application/problem+json`. `Problem` always writes a `type` (default
`about:blank`) and a `title` (defaults to the status reason phrase when omitted), plus optional
`detail`, `instance` and `traceId`. Add your own top-level extension members with `extensions`:

```csharp
return ctx.Problem(409, detail: "Slot already booked.", extensions: new Dictionary<string, object?>
{
    ["slotId"] = slotId,
    ["retryAfterMinutes"] = 15
});
// {"type":"about:blank","title":"Conflict","status":409,"detail":"...","instance":"/bookings","slotId":42,...}

return ElsieResult.Problem(422);          // title defaults to "Unprocessable Content"
return ElsieResult.ValidationProblem(errors); // includes "errors": { field: [messages] }
```

`ctx.Problem(...)` fills `instance` from the request path and `traceId` from `Activity.Current`.

## Content negotiation

`Accept` headers are parsed per RFC 9110 §12.5.1 (comma lists, `q` values, `type/*` and `*/*`,
specificity) and responses add `Vary: Accept` when a header is present.

- A typed endpoint result whose content type no `Accept` range accepts now returns **406**
  problem+json (`Vary: Accept`). No `Accept` or `*/*` keeps the normal result.
- `ElsieResults.Negotiate` picks the best offered representation (highest `q`, then most specific);
  no `Accept` picks the first, nothing acceptable returns **406**.
- Set `ElsieOptions.AutomaticContentNegotiation = false` (for example in `ElsieApp.Configure(o => ...)`)
  when the app sets `Content-Type` itself and wants no automatic `Vary: Accept` or 406 check; explicit
  `ElsieResults.Negotiate` still negotiates.

```csharp
Get("/report", () => ElsieResults.Negotiate(
    ("application/json", ctx => ctx.Json(report)),
    ("text/csv", _ => ElsieResult.Text(report.ToCsv()).WithHeader("Content-Type", "text/csv; charset=utf-8"))));
```

## Files from disk

`ElsieResults.File(path)` streams a file with a strong `ETag`, `Last-Modified`,
`Accept-Ranges: bytes`, conditional `If-None-Match` / `If-Modified-Since` → **304**, a single
`Range` → **206** with `Content-Range`, an unsatisfiable range → **416** with
`Content-Range: bytes */length`, and `If-Range` validation (strong ETag or HTTP-date). The content
type is inferred from the extension unless you pass one; `downloadName` adds `Content-Disposition`.

```csharp
Get("/reports/{name}", (string name) => ElsieResults.File(Path.Combine(reportRoot, name)));
```

## Headers / cookies

```csharp
return result.WithHeader("X-App", "1");
return result.WithVary("Accept-Language", "Origin"); // append + dedupe, never clobbers
return result.WithAddedHeader("Vary", "Accept-Language"); // raw append
return result.WithCookie("sid", value, new ElsieCookieOptions { HttpOnly = true });
ctx.Response.Headers["X-App"] = "1";
ctx.Response.SetCookie("sid", value, options);
```

## See also

- [binding.md](binding.md)
- [hosting-and-aot.md](hosting-and-aot.md) — WebSockets / SSE notes
