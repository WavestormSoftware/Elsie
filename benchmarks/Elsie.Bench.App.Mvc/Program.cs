using Elsie.Bench.Contract;
using Microsoft.AspNetCore.Mvc;

var url = Environment.GetEnvironmentVariable("BENCH_URL") ?? "http://127.0.0.1:5000";

var builder = WebApplication.CreateBuilder(args);
builder.Logging.ClearProviders();
builder.WebHost.UseUrls(url);
builder.Services.AddControllers();
var app = builder.Build();
app.MapControllers();
app.Run();

[ApiController]
public sealed class BenchController : ControllerBase
{
    [HttpGet("/plaintext")]
    public IActionResult PlainText() => Content(BenchData.PlainText, "text/plain; charset=utf-8");

    [HttpGet("/json")]
    public IActionResult JsonMessage() => new JsonResult(BenchData.Message);

    [HttpGet("/users/{id}")]
    public IActionResult GetUser(string id) => Content("user:" + id, "text/plain; charset=utf-8");

    [HttpGet("/query")]
    public IActionResult Query([FromQuery] string name, [FromQuery] string role) =>
        new JsonResult(new QueryDto(name, role));

    [HttpPost("/echo")]
    public IActionResult Echo([FromBody] EchoDto body) => new JsonResult(body);

    [HttpGet("/header-cookie")]
    public IActionResult HeaderCookie()
    {
        Response.Headers[BenchData.HeaderName] = BenchData.HeaderValue;
        Response.Cookies.Append(BenchData.CookieName, BenchData.CookieValue, new CookieOptions { Path = "/" });
        return Content(BenchData.PlainText, "text/plain; charset=utf-8");
    }

    [HttpGet("/json-list")]
    public IActionResult JsonList() => new JsonResult(BenchData.Items);
}
