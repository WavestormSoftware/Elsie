using Elsie;
using Elsie.Web;

// Smallest Elsie app.
//   dotnet run --project samples/Elsie.Sample.HelloWorld
//   GET /  |  GET /hello/Ada

ElsieApp.Run<HelloModule>(args);

public sealed class HelloModule : ElsieModule
{
    public HelloModule()
    {
        Get("/", () => "Hello, world!");
        Get("/hello/{name}", (string name) => $"Hello {name}!");
    }
}
