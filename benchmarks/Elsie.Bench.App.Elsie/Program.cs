using Elsie;
using Elsie.Bench.Contract;
using Elsie.Web;
using Microsoft.Extensions.Logging.Abstractions;

var url = Environment.GetEnvironmentVariable("BENCH_URL") ?? "http://127.0.0.1:5000";

ElsieApp.Create(args)
    .Configure(o =>
    {
        o.ScanEntryAssembly = false;
        // Match the response-header surface of the other benchmark apps: no automatic
        // Vary: Accept and no X-Request-Id echo.
        o.AutomaticContentNegotiation = false;
    })
    .Listen(url)
    .Module<BenchModule>()
    .Server(o =>
    {
        o.Startup.Enabled = false;
        o.LogRequests = false;
        o.RequestLog.Enabled = false;
        o.RequestId.Enabled = false;
        o.KeepAliveMaxRequests = 0;
    })
    .Logging(NullLoggerFactory.Instance)
    .Run();

public sealed class BenchModule : ElsieModule
{
    public BenchModule()
    {
        Get("/plaintext", () => BenchData.PlainText);
        Get("/json", () => BenchData.Message);
        Get("/users/{id}", (string id) => "user:" + id);
        Get("/query", (string name, string role) => new QueryDto(name, role));
        Post("/echo", (EchoDto body) => body);
        Get("/header-cookie", (ElsieContext ctx) =>
        {
            ctx.Response.Headers.Set(BenchData.HeaderName, BenchData.HeaderValue);
            ctx.Response.SetCookie(BenchData.CookieName, BenchData.CookieValue, new ElsieCookieOptions { Path = "/" });
            return BenchData.PlainText;
        });
        Get("/json-list", () => BenchData.Items);
    }
}
