using Carter;
using Elsie.Bench.Contract;

var url = Environment.GetEnvironmentVariable("BENCH_URL") ?? "http://127.0.0.1:5000";

var builder = WebApplication.CreateBuilder(args);
builder.Logging.ClearProviders();
builder.WebHost.UseUrls(url);
builder.Services.AddCarter();
var app = builder.Build();
app.MapCarter();
app.Run();

public sealed class BenchCarterModule : ICarterModule
{
    public void AddRoutes(IEndpointRouteBuilder app)
    {
        app.MapGet("/plaintext", () => Results.Text(BenchData.PlainText, "text/plain; charset=utf-8"));
        app.MapGet("/json", () => Results.Json(BenchData.Message));
        app.MapGet("/users/{id}", (string id) => Results.Text("user:" + id, "text/plain; charset=utf-8"));
        app.MapGet("/query", (string name, string role) => Results.Json(new QueryDto(name, role)));
        app.MapPost("/echo", (EchoDto body) => Results.Json(body));
        app.MapGet("/header-cookie", (HttpContext ctx) =>
        {
            ctx.Response.Headers[BenchData.HeaderName] = BenchData.HeaderValue;
            ctx.Response.Cookies.Append(BenchData.CookieName, BenchData.CookieValue, new CookieOptions { Path = "/" });
            return Results.Text(BenchData.PlainText, "text/plain; charset=utf-8");
        });
        app.MapGet("/json-list", () => Results.Json(BenchData.Items));
    }
}
