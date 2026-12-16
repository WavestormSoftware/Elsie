# Testing

## What you will learn

- Add `Elsie.Testing` to a test project.
- Test handlers without sockets using `ElsieInMemoryHost`.
- Test real HTTP, cookies, and assertions using `ElsieTestHost`.
- Choose the right host for each test.

## Add the test packages

Create an xUnit test project and add the Elsie packages:

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net10.0</TargetFramework>
    <Nullable>enable</Nullable>
    <ImplicitUsings>enable</ImplicitUsings>
    <IsPackable>false</IsPackable>
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Include="Microsoft.NET.Test.Sdk" Version="18.8.1" />
    <PackageReference Include="xunit" Version="2.9.3" />
    <PackageReference Include="xunit.runner.visualstudio" Version="3.1.5" />
    <PackageReference Include="Elsie" Version="0.6.0-beta.1" />
    <PackageReference Include="Elsie.Testing" Version="0.6.0-beta.1" />
  </ItemGroup>
</Project>
```

`Elsie.Testing` is the package for testing **your** app. It provides `ElsieInMemoryHost`,
`ElsieTestHost`, response assertion helpers for `HttpResponseMessage`, and a
`MultipartFormBuilder`.

## A complete test file

The example app has a greeting route, a JSON echo route, and a cookie-protected `/me` route. The
tests show all three testing styles.

```csharp
using System.Text.Json;
using Elsie;
using Elsie.Auth;
using Elsie.Testing;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

public sealed class HelloModule : ElsieModule
{
    public HelloModule()
    {
        Get("/hello/{name}", (string name) => ElsieResults.Ok(new HelloResponse($"Hello {name}")));
    }
}

public sealed record HelloResponse(string Message);

public sealed class EchoModule : ElsieModule
{
    public EchoModule()
    {
        Post("/echo", (EchoRequest body) => ElsieResults.Ok(new EchoResponse(body.Text)));
    }
}

public sealed record EchoRequest(string Text);

public sealed record EchoResponse(string Text);

public sealed class LoginModule : ElsieModule
{
    public LoginModule()
    {
        Post("/login", async (ElsieContext ctx) =>
        {
            await ctx.SignInCookieAsync("ada", roles: ["user"]);
            return ElsieResults.NoContent();
        });
    }
}

public sealed class ProfileModule : ElsieModule
{
    public ProfileModule()
    {
        Use(ElsieAuthGates.RequireAuthenticated());
        Get("/me", (ElsieContext ctx) => ElsieResults.Ok(new ProfileResponse(ctx.GetUser().Identity?.Name)));
    }
}

public sealed record ProfileResponse(string? Name);

public sealed class HelloTests
{
    [Fact]
    public async Task InMemoryHost_Returns_Greeting()
    {
        await using var host = ElsieInMemoryHost.Create(services =>
        {
            services.AddElsieModule<HelloModule>();
        });

        var response = await host.GetAsync("/hello/ada");

        Assert.Equal(200, response.StatusCode);
        using var json = JsonDocument.Parse(response.ReadAsString());
        Assert.Equal("Hello ada", json.RootElement.GetProperty("message").GetString());
    }

    [Fact]
    public async Task LoopbackHost_Binds_Json_Body()
    {
        await using var host = ElsieTestHost.Create(services =>
        {
            services.AddElsieModule<EchoModule>();
        });

        var response = await host.PostJsonAsync("/echo", new EchoRequest("hi"));

        response.AssertStatus(200);
        var body = await response.AssertJsonAsync<EchoResponse>();
        Assert.Equal("hi", body!.Text);
    }

    [Fact]
    public async Task LoopbackHost_Keeps_Cookie_Session()
    {
        await using var host = ElsieTestHost.Create(services =>
        {
            services.AddElsieAuth(o =>
            {
                o.Cookie = new ElsieCookieAuthOptions
                {
                    CookieName = "elsie-test",
                    Secure = false,
                };
                o.Cookie.TicketKeyFromString("test-key-0123456789");
            });
            services.AddElsieModule<LoginModule>();
            services.AddElsieModule<ProfileModule>();
        });

        var anonymous = await host.GetAsync("/me");
        anonymous.AssertStatus(401);

        var login = await host.PostJsonAsync("/login", new { });
        login.AssertStatus(204);

        var me = await host.GetAsync("/me");
        me.AssertStatus(200);
        var profile = await me.AssertJsonAsync<ProfileResponse>();
        Assert.Equal("ada", profile!.Name);
    }
}
```

Run the tests with:

```bash
dotnet test
```

## In-memory host vs loopback host

| | `ElsieInMemoryHost` | `ElsieTestHost` |
|---|---|---|
| Transport | Dispatcher only, no sockets | Real Elsie server on `127.0.0.1` with an ephemeral port |
| Speed | Fastest | Fast enough for integration tests |
| Responses | `ElsieInMemoryResponse` (`StatusCode`, `Headers`, `Body`, `ReadAsString()`) | `HttpResponseMessage` with `Client` |
| Cookies | Not a cookie jar | `HttpClient` has cookies enabled |
| Good for | Handler logic, routing, results, validation, middleware | Auth cookies, status/header assertions, multipart uploads, WebSockets, SSE |
| DI validation | `ValidateOnBuild` and `ValidateScopes` on | Host validation |

Both hosts turn off entry-assembly scanning; register modules explicitly with `AddElsieModule<T>()`.
The in-memory host creates a scoped DI container per request and validates scopes, so a singleton
capturing a scoped service fails the test instead of hiding in production.

## Assertion helpers

When you have an `HttpResponseMessage` (from `ElsieTestHost` or your own `HttpClient`):

```csharp
response.AssertStatus(200);
response.AssertHeader("Content-Type", "application/json; charset=utf-8", StringComparison.OrdinalIgnoreCase);
await response.AssertTextAsync("ok");
var item = await response.AssertJsonAsync<Todo>();
```

Headers can also be checked with `AssertHeaderContains("Content-Type", "json")`. For multipart
routes:

```csharp
var form = new MultipartFormBuilder()
    .AddField("title", "hi")
    .AddFile("file", "a.txt", Encoding.UTF8.GetBytes("data"))
    .Build();
var upload = await host.Client.PostAsync("/upload", form);
upload.AssertStatus(200);
```

To start a fluent app on an ephemeral port yourself (for example to test custom host options):

```csharp
await using var server = await ElsieApp.Create()
    .QuietConsole(false)
    .Listen(System.Net.IPAddress.Loopback, 0)
    .Configure(o => o.ScanEntryAssembly = false)
    .Module<EchoModule>()
    .StartAsync();

using var client = server.CreateClient();
var response = await client.GetAsync("/hello/ada");
```

`ElsieApp.Create().StartAsync()` returns a running server object with `CreateClient()` and
`DisposeAsync()`. Use it when you need the full host pipeline, not just the dispatcher.

## Next

Continue to [Deploy to production](deploy-to-production.md). Reference page: [testing.md](../testing.md).
