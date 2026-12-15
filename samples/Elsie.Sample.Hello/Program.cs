using Elsie;
using Elsie.Web;
using Microsoft.Extensions.DependencyInjection;

// Easy sample — DI, typed route/query, constraints, pipelines (after HelloWorld).
// Try:  GET /  |  GET /hello/Ada  |  GET /hello/Ada?shout=true  |  GET /health  |  GET /items/42

ElsieApp.Create(args)
    .Configure(o => o.ScanEntryAssembly = false)
    .Module<HelloModule>()
    .Services(s =>
    {
        s.AddSingleton<IGreeter, Greeter>();
        s.AddElsieMiddleware(p =>
        {
            p.Use((Func<ElsieContext, ElsieResult, ElsieResult>)((ctx, result) =>
            {
                ctx.Response.Headers["X-Elsie-Sample"] = "hello";
                return result;
            }));
        });
    })
    .Run();

public interface IGreeter
{
    string Greet(string name, bool shout);
}

public sealed class Greeter : IGreeter
{
    public string Greet(string name, bool shout)
    {
        var msg = $"Hello {name}!";
        return shout ? msg.ToUpperInvariant() : msg;
    }
}

public sealed class HelloModule : ElsieModule
{
    public HelloModule(IGreeter greeter)
    {
        Get("/", () => "Elsie Hello sample. Try GET /hello/Ada , /hello/Ada?shout=true , /health , /go , /items/42");

        Get("/hello/{name}", (string name, bool shout = false) => greeter.Greet(name, shout))
            .Named("hello").WithSummary("Greet someone");

        Get("/health", () => new { status = "ok", sample = "hello" });

        Get("/go", () => ElsieResults.RedirectTo("hello", new { name = "redirected" }));

        Get("/items/{id:int}", (int id, ElsieContext ctx) => new { id, source = ctx.Request.Path });
    }
}
