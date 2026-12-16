# Views and templates

Elsie views use `Elsie.Views` (Fluid/Liquid). They are not Razor and are not under ASP.NET conventions.

## Packages and app

```bash
dotnet add package Elsie.Views
```

```csharp
using Elsie;
using Elsie.Views;
using Elsie.Web;
using Microsoft.Extensions.DependencyInjection;

var contentRoot = Directory.GetCurrentDirectory();

ElsieApp.Create(args)
    .ContentRoot(contentRoot)
    .Configure(o => o.ScanEntryAssembly = false)
    .Services(s => s.AddElsieViews(o =>
    {
        o.ContentRoot = contentRoot;
        o.ReloadOnChange = true; // development only is fine; leave off in production if you prefer
    }))
    .Module<HomeModule>()
    .Run();

public sealed class HomeModule : ElsieModule
{
    public HomeModule()
    {
        Get("/", (ElsieContext ctx, CancellationToken ct) =>
            ctx.ViewAsync(
                "home",
                new { Title = "Elsie", Name = "world" },
                cancellationToken: ct));
    }
}
```

`ctx.ViewAsync("home", model, ct)` looks for `Views/home.liquid` under the configured content root (or the view engine's configured template location). `ContentRoot` sets the host root for relative paths such as `Views/`.

## Layout and page

`Views/_Layout.liquid`:

```liquid
<!DOCTYPE html>
<html lang="en">
<head>
  <meta charset="utf-8" />
  <title>{{ Title }}</title>
</head>
<body>
  <main>{% renderbody %}</main>
</body>
</html>
```

`Views/home.liquid`:

```liquid
{% layout "_Layout" %}
<h1>Hello {{ Name }}!</h1>
<p>Rendered by Elsie.Views (Fluid/Liquid).</p>
```

Pass strongly typed or anonymous models with matching property names. Use `{{ value }}` for escaped output; Fluid/Liquid escaping applies by default. Loops and conditionals are Liquid syntax (`{% for item in Items %}...{% endfor %}`, `{% if User %}...{% endif %}`).

## Forms in views

Pass an antiforgery token in the model and render it as a hidden input:

```csharp
Get("/signup", (ElsieContext ctx) =>
    ctx.ViewAsync("signup", new { Token = ctx.GetAntiforgeryToken() }));
```

```liquid
<form method="post" action="/signup">
  <input type="hidden" name="__RequestVerificationToken" value="{{ Token }}" />
  <input name="Email" type="email" />
  <button type="submit">Sign up</button>
</form>
```

## Static files

Serve static assets with Elsie's host `.StaticFiles(o => ...)` registration, not ASP.NET `UseStaticFiles`. Configure the static-file root on the app and keep paths relative to the content root so published output works. Do not assume `wwwroot` is automatically served.

## Rules

- No `.cshtml`, no Razor, no `@model`, no `Microsoft.AspNetCore.Mvc.ViewFeatures`.
- Keep templates in `Views/` and mark them as content if they must copy to publish output.
- `ReloadOnChange = true` is useful in development; avoid file watching in production when not needed.
- When output must be HTML composed in C#, `ElsieResult.Html(...)` is allowed; escape dynamic text.
