# Getting started

## What you will learn

- Install the Elsie CLI.
- Scaffold a new app with `elsie new`.
- Run the app and call its routes.
- Understand the generated `Program.cs` and project file.

## Prerequisites

Install the **.NET 10 SDK** and confirm it is on your `PATH`:

```bash
dotnet --version
```

The version must be `10.x`. Elsie targets `net10.0` only.

## Install the CLI

The `Elsie.Cli` package is a .NET global tool that provides the `elsie` command:

```bash
dotnet tool install -g Elsie.Cli
```

If the tool is already installed, update it with:

```bash
dotnet tool update -g Elsie.Cli
```

Check that it works:

```bash
elsie --help
```

The CLI can scaffold a project, run it with live reload, and list its routes.

## Create and run your first app

Scaffold the minimal template:

```bash
elsie new HelloApp
cd HelloApp
dotnet run
```

`elsie new` creates the folder and files, then prints the restore and run commands. `dotnet run`
restores packages on the first run and prints the bound address, for example
`Listening on http://127.0.0.1:5000/`.

Call the two routes in another terminal:

```bash
curl http://127.0.0.1:5000/
# Hello, Elsie!

curl http://127.0.0.1:5000/hello/Ada
# Hello Ada!
```

While developing, run the app with `elsie dev`:

```bash
elsie dev
```

`elsie dev` runs `dotnet watch`, sets `DOTNET_ENVIRONMENT=Development`, and restarts the app when
source files change. It forwards arguments after `--`. Use `elsie dev --no-watch` to run once without
watching. `elsie routes` prints the routes declared by the app:

```bash
elsie routes
elsie routes --json
```

## What `elsie new` generated

`Program.cs` uses the smallest host entry point and a module:

```csharp
using Elsie;
using Elsie.Web;

// Minimal Elsie app — GET /  |  GET /hello/{name}
ElsieWeb.Run<AppModule>(args);

public sealed class AppModule : ElsieModule
{
    public AppModule()
    {
        Get("/", () => "Hello, Elsie!");
        Get("/hello/{name}", (string name) => $"Hello {name}!");
    }
}
```

The project file references the `Elsie` host package:

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFramework>net10.0</TargetFramework>
    <Nullable>enable</Nullable>
    <ImplicitUsings>enable</ImplicitUsings>
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Include="Elsie" Version="0.6.0-beta.1" />
  </ItemGroup>
</Project>
```

`Elsie` is the HTTP host package. It depends on `Elsie.Core` (modules, routing, results), so one
package reference is enough for a basic app.

## Other ways to start

Create the API template instead of the minimal app:

```bash
elsie new TodosApi --api
cd TodosApi
dotnet run
```

The API template adds `Elsie.Auth`, cookie authentication, antiforgery, and OpenAPI at
`/openapi.json` and `/scalar`.

If you prefer `dotnet new`, install the templates package:

```bash
dotnet new install Elsie.Templates
dotnet new elsie -n HelloApp
dotnet new elsie-api -n TodosApi
```

To add Elsie to an existing project, add the host package:

```bash
dotnet add package Elsie
```

Then write the same minimal entry point:

```csharp
using Elsie;
using Elsie.Web;

ElsieApp.Run<App>(args);

public sealed class App : ElsieModule
{
    public App()
    {
        Get("/", () => "Hello, Elsie!");
        Get("/hello/{name}", (string name) => $"Hello {name}!");
    }
}
```

`ElsieApp.Run<T>(args)` and `ElsieWeb.Run<T>(args)` are equivalent one-liners. For configuration,
services, static files, and OpenAPI, use the fluent host described on the next pages.

## Development vs production

Standalone `ElsieApp.Create(args)` defaults to the **Production** environment. That is safe by
default: unhandled exceptions return a generic RFC 9457 `500` Problem Details response. Set the
environment explicitly for local development when you want the diagnostics page:

```csharp
ElsieApp.Create(args)
    .EnvironmentName("Development")
    .Module<App>()
    .Run();
```

`elsie dev` sets `DOTNET_ENVIRONMENT=Development` for you. Do not set `EnvironmentName("Development")`
in a deployed app. See [development.md](../development.md) for the diagnostics page and startup
output.

## Next

Continue to [Routing and handlers](routing-and-handlers.md). For a shorter reference, see
[getting-started.md](../getting-started.md) and [cli.md](../cli.md).
