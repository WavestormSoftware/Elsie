# Static files

## What you will learn

- Serve a `wwwroot` folder with `.StaticFiles(...)`.
- Choose the request path, cache lifetime, index files, and compression behavior.
- Use fingerprinting and SPA fallback safely.
- Add security headers without accidentally skipping static responses.

## A complete app with static assets

Create `wwwroot/app.css` and `wwwroot/index.html` next to your project file:

```css
/* wwwroot/app.css */
body {
  font-family: system-ui, sans-serif;
  margin: 2rem;
}
```

```html
<!-- wwwroot/index.html -->
<!doctype html>
<html lang="en">
<head>
  <meta charset="utf-8">
  <title>Static files</title>
  <link rel="stylesheet" href="/assets/app.css">
</head>
<body>
  <h1>Served by Elsie</h1>
</body>
</html>
```

```csharp
using Elsie;
using Elsie.Web;

var contentRoot = ResolveContentRoot();

static string ResolveContentRoot()
{
    var cwd = Directory.GetCurrentDirectory();
    if (Directory.Exists(Path.Combine(cwd, "wwwroot")))
    {
        return cwd;
    }

    var project = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", ".."));
    return Directory.Exists(Path.Combine(project, "wwwroot")) ? project : cwd;
}

ElsieApp.Create(args)
    .ContentRoot(contentRoot)
    .Configure(o => o.ScanEntryAssembly = false)
    .StaticFiles(s =>
    {
        s.Root = "wwwroot";
        s.RequestPath = "/assets";
        s.MaxAge = TimeSpan.FromHours(1);
        s.IndexFiles = ["index.html", "default.htm"];
    })
    .Run();
```

Run the app and request:

```bash
curl -i http://127.0.0.1:5000/assets/app.css
curl -i http://127.0.0.1:5000/assets/
```

`GET /assets/app.css` streams `wwwroot/app.css`. `GET /assets/` serves `wwwroot/index.html`.
`Root` is resolved relative to the host content root. Path traversal (`..`) is rejected, and the
content type is inferred from the file extension. To serve the site at the root instead, use
`RequestPath = "/"`.

## Caching and conditional requests

By default Elsie streams files instead of buffering them and supports:

- `ETag` with `If-None-Match` returning **304 Not Modified**;
- `Last-Modified` with `If-Modified-Since` returning **304**;
- single-range `Range` requests returning **206** with `Content-Range`;
- `Accept-Ranges: bytes`.

`MaxAge` sets the cache lifetime for normal files. Fingerprinted names with a content-hash segment,
such as `app.4f3a9c1d.js`, are served with `Cache-Control: public, max-age=31536000, immutable` when
`ImmutableFingerprintedAssets` is enabled (the default). Names like `app.min.js` without a hash keep
the normal policy.

## Precompressed assets

`EnablePrecompressedFiles` is on by default. If `app.css.br` or `app.css.gz` exists next to
`app.css` and is not older than the original, Elsie serves the compressed sibling when the client
accepts it. Brotli wins over gzip, and the response gets `Content-Encoding` plus
`Vary: Accept-Encoding`.

Create the compressed files at build time:

```bash
brotli -k -f wwwroot/app.css
gzip -9 -k -f wwwroot/app.css
```

Elsie does not compress static files on the fly. Dynamic responses use the response compression
middleware instead. Range requests always receive the identity bytes.

## SPA fallback

For a single-page app, return `index.html` for extension-less navigation requests:

```csharp
.StaticFiles(s =>
{
    s.Root = "wwwroot";
    s.RequestPath = "/";
    s.SpaFallback = "index.html";
})
```

GET and HEAD requests that prefer HTML and do not match a file receive the fallback with
`Cache-Control: no-cache`. Missing files with an extension (broken bundles) and requests sending
`Accept: application/json` still return **404**, so the fallback does not hide API mistakes.

## Security headers and order

Static files short-circuit inside the pipeline. If you use `ElsieSecurityHeaders.DefaultAfter()`
or another after-middleware for headers, register that middleware **before** `.StaticFiles(...)` if
you want the headers on static responses too. Set `MaxAge` deliberately and keep uploaded files out
of the static root.

## Next

Continue to [JSON APIs and Problem Details](json-and-problem-details.md). Reference pages:
[static-files.md](../static-files.md) and [hosting-and-aot.md](../hosting-and-aot.md).
