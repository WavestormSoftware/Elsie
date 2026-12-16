# Sessions and flash

## What you will learn

- Enable server-side app sessions with `AddElsieSession`.
- Store and read typed values with `ctx.Session()`.
- Use one-shot flash messages.
- Rotate and abandon sessions at sign-in and sign-out.

## A complete session app

App sessions keep data on the server behind an opaque session cookie. Values are JSON-serialized,
so reads return a fresh object graph.

```csharp
using Elsie;
using Elsie.Web;
using Microsoft.Extensions.DependencyInjection;

var app = ElsieApp.Create(args)
    .Configure(o => o.ScanEntryAssembly = false)
    .Services(s => s.AddElsieSession(o =>
    {
        o.CookieName = "elsie.session";
        o.IdleTimeout = TimeSpan.FromMinutes(20);
        o.SlidingExpiration = true;
        // Secure=true is the default. Set false only for plain-HTTP local development.
        o.Secure = false;
    }))
    .Module<CartModule>();

app.Run();

public sealed class CartModule : ElsieModule
{
    public CartModule()
    {
        Post("/cart/add", (string item, ElsieContext ctx) =>
        {
            var session = ctx.Session();
            var cart = session.Get<List<string>>("cart") ?? [];
            cart.Add(item);
            session.Set("cart", cart);
            return ElsieResults.Ok(new { cart, count = cart.Count });
        });

        Get("/cart", (ElsieContext ctx) =>
        {
            var cart = ctx.Session().Get<List<string>>("cart") ?? [];
            return ElsieResults.Ok(cart);
        });

        Post("/checkout", (ElsieContext ctx) =>
        {
            var session = ctx.Session();
            var cart = session.Get<List<string>>("cart") ?? [];
            session.Remove("cart");
            session.SetFlash("notice", $"Checked out {cart.Count} item(s).");
            return ElsieResult.Redirect("/checkout/done");
        });

        Get("/checkout/done", (ElsieContext ctx) =>
        {
            var notice = ctx.Session().GetFlash<string>("notice")
                ?? "No recent checkout.";
            return ElsieResult.Html(
                $"<!doctype html><html><body><p>{System.Net.WebUtility.HtmlEncode(notice)}</p></body></html>");
        });
    }
}
```

Try it with curl and a cookie jar:

```bash
curl -s -c cookies.txt -X POST 'http://127.0.0.1:5000/cart/add?item=book'
curl -s -b cookies.txt http://127.0.0.1:5000/cart
curl -s -i -b cookies.txt -c cookies.txt -X POST http://127.0.0.1:5000/checkout
curl -s -b cookies.txt http://127.0.0.1:5000/checkout/done
```

The first `/checkout/done` returns the flash notice. A second request returns `"No recent checkout."`
because `GetFlash<T>` reads and removes the entry. Use `PeekFlash<T>(key)` to read without consuming
it, and `HasFlash(key)` to check whether a value exists.

## Session operations

| Call | Behavior |
|------|----------|
| `session.Get<T>(key)` | Read a value, or default when missing |
| `session.Set<T>(key, value)` | Store a value (marks the session dirty) |
| `session.Remove(key)` | Remove one key |
| `session.Clear()` | Clear all values, including flash entries |
| `session.SetFlash<T>(key, value)` | Store a one-shot flash value |
| `session.GetFlash<T>(key)` | Read and remove a flash value |
| `session.PeekFlash<T>(key)` | Read a flash value without removing it |
| `session.RegenerateId()` | Rotate the session id |
| `session.Abandon()` | Delete the server entry and expire the cookie |

Call `RegenerateId()` after a successful sign-in to prevent session fixation, and `Abandon()` on
sign-out. `IsNew`, `IsDirty`, `IsAbandoned`, and `Keys` are available for diagnostics and tests.

The session middleware loads the session before the pipeline and saves it after the request. A
cookie is written only when the session is new or changed. When `SlidingExpiration` is true, each
request refreshes the server-side idle timeout; when false, an idle session expires after
`IdleTimeout`.

## Storage and production

The default store is `InMemoryElsieSessionDataStore`, bounded by `MaxEntries` (100,000 by default)
with idle expiry and eviction of the oldest entries. It is **single-server only**. For multiple
servers, use Redis with `Elsie.Extensions.Redis`:

```csharp
using Elsie;
using Elsie.Extensions.Redis;
using Elsie.Web;
using Microsoft.Extensions.DependencyInjection;
using StackExchange.Redis;

var connectionString = Environment.GetEnvironmentVariable("REDIS") ?? "localhost:6379";
var redis = await ConnectionMultiplexer.ConnectAsync(connectionString);

ElsieApp.Create(args)
    .Services(s =>
    {
        s.AddElsieRedis(redis, o => o.KeyPrefix = "myapp:");
        s.AddElsieSession(o =>
        {
            o.CookieName = "elsie.session";
            o.Secure = true;
        });
    })
    .Run();
```

Also keep the session cookie `Secure = true`, `HttpOnly = true`, and `SameSite = Lax` in
production. Sessions are not a replacement for authentication or authorization. Cookie
authentication has its own session store (`IElsieSessionStore`); see [auth.md](../auth.md).

## Next

Continue to [Security basics](security.md). Reference pages: [sessions.md](../sessions.md) and
[security.md](../security.md).
