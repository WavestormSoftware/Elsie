# JSON APIs and Problem Details

## What you will learn

- Return JSON objects and explicit status codes from handlers.
- Bind JSON request bodies and return validation errors.
- Use RFC 9457 Problem Details for every error response.
- Configure JSON serialization and content negotiation.

## A complete JSON API

Any JSON-capable endpoint returns JSON serialization with web defaults (camelCase, case-insensitive
reads, numbers as numbers). `ElsieResults` uses the app's JSON options; the equivalent
`ElsieResult.Json(...)` helper uses Elsie's default options unless you pass your own.

```csharp
using System.Collections.Concurrent;
using System.Text.Json;
using Elsie;
using Elsie.Web;

var app = ElsieApp.Create(args)
    .Configure(o =>
    {
        o.ScanEntryAssembly = false;
        o.JsonSerializerOptions = new JsonSerializerOptions(JsonSerializerDefaults.Web)
        {
            WriteIndented = true,
        };
    })
    .Module<OrdersModule>();

app.Run();

public sealed record Order(Guid Id, string Sku, int Quantity);

public sealed record CreateOrder(string Sku, int Quantity);

public sealed class OrdersModule : ElsieModule
{
    private readonly ConcurrentDictionary<Guid, Order> _orders = new();

    public OrdersModule()
    {
        var orders = Group("/api/orders").WithTags("orders");

        orders.Get("/{id:guid}", (Guid id) =>
            _orders.TryGetValue(id, out var order)
                ? ElsieResults.Ok(order)
                : ElsieResults.Problem(404, "Not Found", "Order not found."))
            .Named("getOrder");

        orders.Post("/", async (ElsieContext ctx, CancellationToken ct) =>
        {
            var bind = await ctx.BindJsonAsync<CreateOrder>(ct);
            if (!bind.IsSuccess)
            {
                return bind.Error!;
            }

            var body = bind.Value!;
            var errors = new Dictionary<string, string[]>(StringComparer.Ordinal);
            if (string.IsNullOrWhiteSpace(body.Sku))
            {
                errors["sku"] = ["SKU is required."];
            }

            if (body.Quantity < 1)
            {
                errors["quantity"] = ["Quantity must be at least 1."];
            }

            if (errors.Count > 0)
            {
                return ElsieResult.ValidationProblem(errors, options: ctx.JsonSerializerOptions);
            }

            var order = new Order(Guid.NewGuid(), body.Sku, body.Quantity);
            _orders[order.Id] = order;
            return ctx.Json(order, 201).WithHeader("Location", $"/api/orders/{order.Id}");
        });

        orders.Post("/conflict", (ElsieContext ctx) =>
            ctx.Problem(
                409,
                detail: "Slot already booked.",
                extensions: new Dictionary<string, object?>
                {
                    ["slotId"] = 42,
                    ["retryAfterMinutes"] = 15,
                }));
    }
}
```

Call it with `curl`:

```bash
curl -s -X POST http://127.0.0.1:5000/api/orders \
  -H 'Content-Type: application/json' \
  -d '{"sku":"WIDGET-1","quantity":2}'
```

With default Elsie wiring, a missing or malformed JSON body returns `400` or `415` automatically
before the handler runs. Use `ctx.BindJsonAsync<T>` when you want to inspect the result yourself.
Binding failures are already Problem Details `ElsieResult` values (`bind.Error`).

## Problem Details (RFC 9457)

Every built-in error from Elsie is `application/problem+json` with a `type` (default
`about:blank`), `title`, `status`, and optional `detail`. `ctx.Problem(...)` also fills `instance`
from the request path and `traceId` from `Activity.Current`. Add custom fields through
`extensions`:

```csharp
return ctx.Problem(
    409,
    detail: "Slot already booked.",
    extensions: new Dictionary<string, object?>
    {
        ["slotId"] = slotId,
        ["retryAfterMinutes"] = 15,
    });
```

For validation errors, send a dictionary of field names to message arrays:

```csharp
var errors = new Dictionary<string, string[]>(StringComparer.Ordinal)
{
    ["sku"] = ["SKU is required."],
};

return ElsieResult.ValidationProblem(errors, options: ctx.JsonSerializerOptions);
```

`ElsieResults.ValidationProblem` produces a **400** Problem Details body with an `errors` object.
With the optional `Elsie.Validation` package you can validate DataAnnotations models directly:

```bash
dotnet add package Elsie.Validation
```

```csharp
using System.ComponentModel.DataAnnotations;
using Elsie;
using Elsie.Validation;
using Elsie.Web;
using Microsoft.Extensions.DependencyInjection;

ElsieApp.Create(args)
    .Services(s => s.AddElsieDataAnnotationsValidation())
    .Module<ValidatedOrdersModule>()
    .Run();

public sealed class ValidatedCreateOrder
{
    [Required]
    public string Sku { get; set; } = "";

    [Range(1, 1000)]
    public int Quantity { get; set; }
}

public sealed class ValidatedOrdersModule : ElsieModule
{
    public ValidatedOrdersModule()
    {
        Post("/validated-orders", async (ElsieContext ctx, CancellationToken ct) =>
        {
            var bind = await ctx.BindJsonAsync<ValidatedCreateOrder>(ct);
            if (!bind.IsSuccess)
            {
                return bind.Error!;
            }

            if (ctx.ValidateWithDataAnnotations(bind.Value!) is { } invalid)
            {
                return invalid;
            }

            return ctx.Json(bind.Value);
        });
    }
}
```

## Status helpers

| Helper | Result |
|--------|--------|
| `ElsieResults.Ok(body)` | 200 JSON |
| `ElsieResults.CreatedAt("routeName", new { id }, body)` | 201 JSON + `Location` |
| `ElsieResults.Created(body, location)` | 201 JSON + optional `Location` |
| `ElsieResults.Accepted(body)` | 202 JSON |
| `ElsieResults.NoContent()` | 204 |
| `ElsieResult.BadRequest("detail")` | 400 Problem Details |
| `ElsieResult.Unauthorized("detail")` | 401 Problem Details |
| `ElsieResult.Forbidden("detail")` | 403 Problem Details |
| `ElsieResult.NotFound("detail")` | 404 Problem Details |
| `ElsieResults.Conflict()` | 409 with no body |
| `ElsieResults.UnprocessableEntity()` | 422 with no body |

## Content negotiation

`ElsieResults.Negotiate` picks the best offered representation from the request `Accept` header.
If no offered media type is acceptable it returns **406** Problem Details with `Vary: Accept`.

```csharp
ElsieApp.Create(args)
    .Get("/report", () =>
    {
        var report = new { Total = 2 };
        return ElsieResults.Negotiate(
            ("application/json", ctx => ctx.Json(report)),
            ("text/csv", _ => ElsieResult.Text("total\n2\n")
                .WithHeader("Content-Type", "text/csv; charset=utf-8")));
    })
    .Run();
```

Typed JSON endpoint results also negotiate against `Accept`, so a client that accepts only
`text/csv` gets **406** instead of an unexpected JSON body.

## Next

Continue to [Forms and antiforgery](forms-and-antiforgery.md). Reference pages:
[binding.md](../binding.md), [results.md](../results.md), and [endpoints.md](../endpoints.md).
