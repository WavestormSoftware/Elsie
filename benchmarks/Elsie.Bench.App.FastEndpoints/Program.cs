using Elsie.Bench.Contract;
using FastEndpoints;

var url = Environment.GetEnvironmentVariable("BENCH_URL") ?? "http://127.0.0.1:5000";

var builder = WebApplication.CreateBuilder(args);
builder.Logging.ClearProviders();
builder.WebHost.UseUrls(url);
builder.Services.AddFastEndpoints();
var app = builder.Build();
app.UseFastEndpoints();
app.Run();

public sealed class PlainTextEndpoint : EndpointWithoutRequest
{
    public override void Configure()
    {
        Get("/plaintext");
        AllowAnonymous();
    }

    public override async Task HandleAsync(CancellationToken ct) =>
        await Send.StringAsync(BenchData.PlainText, contentType: "text/plain; charset=utf-8", cancellation: ct);
}

public sealed class JsonEndpoint : EndpointWithoutRequest<MessageDto>
{
    public override void Configure()
    {
        Get("/json");
        AllowAnonymous();
    }

    public override Task HandleAsync(CancellationToken ct) =>
        Send.OkAsync(BenchData.Message, ct);
}

public sealed class GetUserRequest
{
    public string Id { get; set; } = string.Empty;
}

public sealed class GetUserEndpoint : Endpoint<GetUserRequest>
{
    public override void Configure()
    {
        Get("/users/{id}");
        AllowAnonymous();
    }

    public override Task HandleAsync(GetUserRequest req, CancellationToken ct) =>
        Send.StringAsync("user:" + req.Id, contentType: "text/plain; charset=utf-8", cancellation: ct);
}

public sealed class QueryRequest
{
    public string Name { get; set; } = string.Empty;
    public string Role { get; set; } = string.Empty;
}

public sealed class QueryEndpoint : Endpoint<QueryRequest, QueryDto>
{
    public override void Configure()
    {
        Get("/query");
        AllowAnonymous();
    }

    public override Task HandleAsync(QueryRequest req, CancellationToken ct) =>
        Send.OkAsync(new QueryDto(req.Name, req.Role), ct);
}

public sealed class EchoEndpoint : Endpoint<EchoDto, EchoDto>
{
    public override void Configure()
    {
        Post("/echo");
        AllowAnonymous();
    }

    public override Task HandleAsync(EchoDto req, CancellationToken ct) =>
        Send.OkAsync(req, ct);
}

public sealed class HeaderCookieEndpoint : EndpointWithoutRequest
{
    public override void Configure()
    {
        Get("/header-cookie");
        AllowAnonymous();
    }

    public override Task HandleAsync(CancellationToken ct)
    {
        HttpContext.Response.Headers[BenchData.HeaderName] = BenchData.HeaderValue;
        HttpContext.Response.Cookies.Append(BenchData.CookieName, BenchData.CookieValue, new CookieOptions { Path = "/" });
        return Send.StringAsync(BenchData.PlainText, contentType: "text/plain; charset=utf-8", cancellation: ct);
    }
}

public sealed class JsonListEndpoint : EndpointWithoutRequest<ItemDto[]>
{
    public override void Configure()
    {
        Get("/json-list");
        AllowAnonymous();
    }

    public override Task HandleAsync(CancellationToken ct) =>
        Send.OkAsync(BenchData.Items, ct);
}
