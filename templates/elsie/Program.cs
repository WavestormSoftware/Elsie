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
