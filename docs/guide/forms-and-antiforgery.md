# Forms and antiforgery

## What you will learn

- Render an HTML form with an antiforgery token.
- Bind form fields to a model and validate with DataAnnotations.
- Handle multipart file uploads.
- Configure antiforgery for local HTTP and for production.

## Packages

Add the optional validation package. Antiforgery is in `Elsie.Auth`, and this page renders HTML
directly so you do not need a view package.

```bash
dotnet add package Elsie.Auth
dotnet add package Elsie.Validation
```

## A complete signup form

The following app registers antiforgery and DataAnnotations validation, renders a form with
`__RequestVerificationToken`, and validates the posted values.

```csharp
using System.ComponentModel.DataAnnotations;
using Elsie;
using Elsie.Auth;
using Elsie.Validation;
using Elsie.Web;

var app = ElsieApp.Create(args)
    .EnvironmentName("Development")
    .Configure(o => o.ScanEntryAssembly = false)
    .Services(s =>
    {
        // Global CSRF gate on by default. Secure=false is for plain-HTTP local development only.
        s.AddElsieAntiforgery(o => o.Secure = false);
        s.AddElsieDataAnnotationsValidation();
    })
    .Module<SignupModule>();

app.Run();

public sealed class SignupForm
{
    [Required, EmailAddress]
    public string Email { get; set; } = "";

    [Required, MinLength(8)]
    public string Password { get; set; } = "";
}

public sealed class SignupModule : ElsieModule
{
    public SignupModule()
    {
        Get("/signup", (ElsieContext ctx) =>
        {
            var token = ctx.GetAntiforgeryToken();
            return ElsieResult.Html($"""
                <!doctype html>
                <html lang="en">
                <head><meta charset="utf-8"><title>Sign up</title></head>
                <body>
                  <h1>Sign up</h1>
                  <form method="post" action="/signup">
                    <input type="hidden" name="__RequestVerificationToken" value="{token}">
                    <label>Email <input type="email" name="Email" required></label>
                    <label>Password <input type="password" name="Password" minlength="8" required></label>
                    <button type="submit">Create account</button>
                  </form>
                </body>
                </html>
                """);
        });

        Post("/signup", async (ElsieContext ctx, CancellationToken ct) =>
        {
            var bind = await ctx.BindFormAsync<SignupForm>(ct);
            if (!bind.IsSuccess)
            {
                return bind.Error!;
            }

            if (ctx.ValidateWithDataAnnotations(bind.Value!) is { } invalid)
            {
                return invalid;
            }

            return ElsieResult.Redirect("/welcome");
        });

        Get("/welcome", () => ElsieResult.Html("<h1>Welcome aboard.</h1>"));
    }
}
```

`GET /signup` calls `ctx.GetAntiforgeryToken()`, which sets the `elsie-csrf` cookie and returns a
token for the hidden form field. `POST /signup` is checked by the global antiforgery gate before the
handler runs. The body is buffered once and reused by `ctx.BindFormAsync<SignupForm>(ct)`.

If the token is missing or does not match the cookie, the request gets **403** Problem Details
before the handler. Invalid or missing form values get a **413/415/400** Problem Details response.
`ValidateWithDataAnnotations` returns a **400** Problem Details body with an `errors` object keyed
by property name, or `null` when the model is valid.

For JavaScript clients, send the token in the `X-CSRF-TOKEN` header instead of a hidden field. The
token endpoint is just a route that returns `ctx.GetAntiforgeryToken()`:

```csharp
Get("/csrf", (ElsieContext ctx) => ElsieResults.Ok(new { token = ctx.GetAntiforgeryToken() }));
```

## File uploads

For multipart forms, bind `ElsieFormFile` directly:

```csharp
Post("/avatar", async (ElsieContext ctx, CancellationToken ct, ElsieFormFile avatar) =>
{
    if (avatar.Length == 0)
    {
        return ElsieResults.Problem(400, "Bad Request", "The file is empty.");
    }

    var safeName = System.IO.Path.GetFileName(avatar.FileName ?? "upload.bin");
    await using var input = avatar.OpenReadStream();
    await using var output = File.Create(System.IO.Path.Combine(System.IO.Path.GetTempPath(), safeName));
    await input.CopyToAsync(output, ct);
    return ElsieResults.Ok(new { file = safeName, bytes = avatar.Length });
});
```

To read fields and files together and dispose temp files explicitly, use `ctx.ReadFormAsync`:

```csharp
Post("/upload", async (ElsieContext ctx, CancellationToken ct) =>
{
    var read = await ctx.ReadFormAsync(ct);
    if (!read.IsSuccess)
    {
        return read.Error!;
    }

    using var form = read.Value!;
    var title = form.GetField("title") ?? "";
    var file = form.GetFile("file");
    if (file is null)
    {
        return ElsieResult.BadRequest("File is required.");
    }

    await using var stream = file.OpenReadStream();
    return ctx.Json(new { title, file.FileName, file.Length, file.ContentType });
});
```

Limits come from `ElsieOptions` and default to 4 MiB for the bound body, 20 MiB per file, and 20
files. Spilled temp files are removed when the form or file is disposed. Never trust the client
file name for a destination path; use a generated name or `System.IO.Path.GetFileName` inside a dedicated
upload directory.

## Local development and production

- For plain-HTTP local development, set `Secure = false` on the antiforgery cookie. Without this,
  the browser does not store the `Secure` cookie and every POST fails verification.
- In production, keep `Secure = true` (the default), run behind HTTPS, and provide a stable signing
  key through `ElsieAntiforgeryOptions.SigningKey` or `ElsieAuthOptions.Cookie.TicketKey`. Startup
  fails in non-Development environments when neither key is configured.
- Do not disable the global gate. If you set `ApplyGlobally = false`, guard each mutating route with
  `Use(ElsieAntiforgeryService.RequireAntiforgery())`.

## Next

Continue to [Sessions and flash](sessions-and-flash.md). Reference pages:
[binding.md](../binding.md), [auth.md](../auth.md), and [security.md](../security.md).
