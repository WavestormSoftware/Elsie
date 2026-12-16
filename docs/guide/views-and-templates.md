# Views and templates

## What you will learn

- Add the `Elsie.Views` package.
- Configure the view content root.
- Render a Fluid/Liquid template from a handler.
- Use a layout, model values, and development reload.

## Install the views package

`Elsie.Views` renders Fluid/Liquid templates and has no ASP.NET dependency:

```bash
dotnet add package Elsie.Views
```

## A complete app with a layout

Create `Views/home.liquid` and `Views/_Layout.liquid` next to your project file. The sample app
below resolves the content root whether it is started from the project directory or from `bin/`.

```csharp
using Elsie;
using Elsie.Views;
using Elsie.Web;
using Microsoft.Extensions.DependencyInjection;

var contentRoot = ResolveContentRoot();

static string ResolveContentRoot()
{
    var cwd = Directory.GetCurrentDirectory();
    if (Directory.Exists(Path.Combine(cwd, "Views")))
    {
        return cwd;
    }

    var project = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", ".."));
    return Directory.Exists(Path.Combine(project, "Views")) ? project : cwd;
}

ElsieApp.Create(args)
    .ContentRoot(contentRoot)
    .Configure(o => o.ScanEntryAssembly = false)
    .Module<HomeModule>()
    .Services(s =>
    {
        s.AddElsieViews(o =>
        {
            o.ContentRoot = contentRoot;
            o.ReloadOnChange = true;
        });
    })
    .Run();

public sealed class HomeModule : ElsieModule
{
    public HomeModule()
    {
        Get("/", (ElsieContext ctx, CancellationToken ct) =>
            ctx.ViewAsync(
                "home",
                new { Title = "Elsie", Name = "world" },
                cancellationToken: ct))
            .WithSummary("Home")
            .WithTags("pages");
    }
}
```

`ContentRoot(contentRoot)` sets the host root used for relative paths. `AddElsieViews` registers the
view engine, and `o.ContentRoot` tells the engine where the `Views/` folder lives.
`ReloadOnChange = true` is useful during development; leave it off in production if you do not want
the engine checking files for changes.

## The layout and page templates

`Views/_Layout.liquid` defines the outer HTML and renders the page body with `{% renderbody %}`:

```liquid
<!DOCTYPE html>
<html lang="en">
<head>
  <meta charset="utf-8" />
  <title>{{ Title }}</title>
  <style>
    body { font-family: system-ui, sans-serif; margin: 2rem; }
    .muted { color: #666; font-size: 0.9rem; }
  </style>
</head>
<body>
  <main>{% renderbody %}</main>
</body>
</html>
```

`Views/home.liquid` selects the layout with `{% layout '_Layout.liquid' %}` and uses the model
properties passed to `ctx.ViewAsync`:

```liquid
{% layout '_Layout.liquid' %}
<h1>Hello {{ Name }}!</h1>
<p>Rendered by Elsie.Views (Fluid / Liquid)</p>
<p class="muted">{{ Request.Path }}</p>
```

`ctx.ViewAsync("home", model, cancellationToken: ct)` looks up `Views/home.liquid`, applies the
layout, and returns an `ElsieResult` with `text/html`. The model can be an anonymous object, a
record, or a dictionary; its properties are available by name in the template.

## Passing a model to a list page

The same pattern works for any page. For example, add a second template and handler that renders a
list:

```csharp
public sealed record TodoItem(Guid Id, string Title, bool Done);

public sealed class TodosPageModule : ElsieModule
{
    private readonly TodoItem[] _items =
    [
        new(Guid.NewGuid(), "Read the guide", false),
        new(Guid.NewGuid(), "Write an app", true),
    ];

    public TodosPageModule()
    {
        Get("/todos", (ElsieContext ctx, CancellationToken ct) =>
            ctx.ViewAsync(
                "todos",
                new { Title = "Todos", Items = _items },
                cancellationToken: ct));
    }
}
```

```liquid
{% layout '_Layout.liquid' %}
<h1>{{ Title }}</h1>
<ul>
{% for item in Items %}
  <li>{{ item.Title }}{% if item.Done %} (done){% endif %}</li>
{% endfor %}
</ul>
```

Fluid conventions apply to layouts and partials (`_Layout.liquid` and other underscore-prefixed
templates). The engine seam is `IElsieViewEngine` if you need a custom engine.

Static CSS and images belong outside the templates: serve them with `.StaticFiles(...)`, covered on
the next page. In production, publish the `Views/` folder with the app and set the content root to
its deployed location.

## Next

Continue to [Static files](static-files.md). Reference pages: [views.md](../views.md) and the runnable
[Elsie.Sample.Views](../../samples/Elsie.Sample.Views/Program.cs) sample.
