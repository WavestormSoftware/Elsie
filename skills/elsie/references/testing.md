# Testing

Add `Elsie` and `Elsie.Testing` to the test project (xUnit shown; NUnit works too). Do not use `WebApplicationFactory`, `TestServer`, or `Microsoft.AspNetCore.Mvc.Testing`.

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

## Complete test file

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
    public async Task LoopbackHost_Uses_Real_Http()
    {
        await using var host = ElsieTestHost.Create(services =>
        {
            services.AddElsieModule<HelloModule>();
        });

        var response = await host.GetAsync("/hello/ada");

        response.AssertStatus(200);
        var body = await response.AssertJsonAsync<HelloResponse>();
        Assert.Equal("Hello ada", body!.Message);
    }
}
```

`ElsieInMemoryHost` runs the dispatcher with no sockets and validates DI scopes per request (`ValidateOnBuild`, `ValidateScopes`). `ElsieTestHost` starts a real Elsie server on `127.0.0.1` with an ephemeral port and an `HttpClient` cookie jar.

## Choosing a host

| | `ElsieInMemoryHost` | `ElsieTestHost` |
|---|---|---|
| Transport | Dispatcher only | Real loopback server |
| Speed | Fastest | Fast enough for integration |
| Responses | `ElsieInMemoryResponse` (`StatusCode`, `Headers`, `Body`, `ReadAsString()`) | `HttpResponseMessage` (`AssertStatus`, `AssertJsonAsync<T>`) |
| Cookies | No cookie jar | Cookie jar enabled |
| Use for | Routing, results, validation, middleware | Auth cookies, real HTTP, headers, multipart, WebSockets, SSE |

Both disable entry-assembly scanning; register modules with `services.AddElsieModule<MyModule>()`. Register needed services in the same lambda (`services.AddElsieAuth(...)`, `services.AddSingleton(...)`).

## Assertions and helpers

```csharp
response.AssertStatus(200);
var dto = await response.AssertJsonAsync<MyDto>();
await host.PostJsonAsync("/echo", new EchoRequest("hi"));
```

For auth cookies use `ElsieTestHost` with `ElsieCookieAuthOptions { Secure = false }` and a test `TicketKeyFromString("test-key-0123456789")`. Check anonymous access returns 401, login sets a cookie, and a later authenticated request succeeds.

Run tests with `dotnet test` from the repo/app root.
