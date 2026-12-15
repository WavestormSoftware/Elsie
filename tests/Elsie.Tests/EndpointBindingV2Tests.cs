using System.Security.Claims;
using System.Text;
using System.Text.Json;
using Elsie.Endpoints;
using Elsie.Routing;
using Elsie.Validation;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Elsie.Tests;

public class EndpointBindingV2Tests
{
    private sealed record CreateUser(string Name, int Age);

    private sealed record UserView(int Id, string Name);

    private sealed record PagedQuery(string Q, int Page = 1);

    private sealed class FilterQuery
    {
        public string? Q { get; set; }

        public int Page { get; set; } = 1;
    }

    private sealed class PagedQueryValidator : IElsieValidator<PagedQuery>
    {
        public IReadOnlyDictionary<string, string[]> Validate(PagedQuery value) =>
            value.Q == "bad"
                ? new Dictionary<string, string[]> { ["Q"] = ["Q must not be 'bad'."] }
                : new Dictionary<string, string[]>();
    }

    public sealed class DelegateModule : ElsieModule
    {
        public DelegateModule()
        {
            Get("/m/hello/{name}", (string name, int times = 1) => new UserView(times, $"hi {name}"));
            Post("/m/users", (CreateUser body) => new UserView(1, body.Name));
            Get("/m/items", ([AsParameters] PagedQuery query) => new { query.Q, query.Page });
            Get("/m/filter", ([AsParameters] FilterQuery query) => new { query.Q, query.Page });
            Get("/m/me", (ClaimsPrincipal user) => user.Identity?.Name ?? "anon");
            Get("/m/cookie", ([FromCookie("sid")] string sid) => sid);
            Post("/m/upload", (ElsieFormFile file, [FromForm("title")] string title) =>
                $"{title}:{file.FileName}:{Encoding.UTF8.GetString(file.ToArray())}");
            Post("/m/upload-many", (IReadOnlyList<ElsieFormFile> files) => files.Count.ToString());
            Post("/m/form", ([FromForm] string title, [FromForm] int count) => $"{title}:{count}");
        }
    }

    public sealed class GroupModule : ElsieModule
    {
        public GroupModule()
        {
            var api = Group("/api")
                .RequireAuthorization("admin")
                .WithTags("Api")
                .WithFilter((ctx, next) =>
                {
                    ctx.Context.Response.Headers["X-Group"] = "1";
                    return next(ctx);
                });

            api.Get("/ping", () => "pong").Named("ping");
            api.Get("/go", () => ElsieResults.RedirectTo("ping"));
            api.Post("/created", () => ElsieResults.CreatedAt("ping"));
        }
    }

    private static ServiceProvider BuildModule<TModule>(Action<IServiceCollection>? services = null)
        where TModule : ElsieModule
    {
        var collection = new ServiceCollection();
        collection.AddElsie(o => o.ScanEntryAssembly = false);
        collection.AddElsieModule<TModule>();
        services?.Invoke(collection);
        return collection.BuildServiceProvider();
    }

    private static ServiceProvider BuildEndpoints(Action<IElsieEndpointRouteBuilder> map)
    {
        var collection = new ServiceCollection();
        collection.AddElsieEndpoints(map, o => o.ScanEntryAssembly = false);
        return collection.BuildServiceProvider();
    }

    private static async Task<(int Status, string Body, string? ContentType, ElsieHttpResponse Response)> SendAsync(
        ServiceProvider provider,
        ElsieRequest request)
    {
        var dispatcher = provider.GetRequiredService<ElsieDispatcher>();
        var outcome = await dispatcher.DispatchAsync(request);
        var response = ElsieHttpResponse.FromDispatch(outcome);
        Assert.NotNull(response);
        var body = Encoding.UTF8.GetString(await response!.BufferBodyAsync());
        return (response.StatusCode, body, response.ContentType, response);
    }

    private static ElsieRequest Json(string method, string path, object value)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(value);
        return new ElsieRequest(
            method,
            path,
            body: new MemoryStream(bytes),
            contentLength: bytes.Length,
            contentType: "application/json");
    }

    private static ElsieRequest Multipart(
        string method,
        string path,
        string boundary,
        params (string Name, string? FileName, string ContentType, string Content)[] parts)
    {
        var sb = new StringBuilder();
        foreach (var part in parts)
        {
            sb.Append("--").Append(boundary).Append("\r\n");
            if (part.FileName is null)
            {
                sb.Append($"Content-Disposition: form-data; name=\"{part.Name}\"\r\n\r\n");
            }
            else
            {
                sb.Append($"Content-Disposition: form-data; name=\"{part.Name}\"; filename=\"{part.FileName}\"\r\n");
                sb.Append($"Content-Type: {part.ContentType}\r\n\r\n");
            }

            sb.Append(part.Content).Append("\r\n");
        }

        sb.Append("--").Append(boundary).Append("--\r\n");
        var bytes = Encoding.UTF8.GetBytes(sb.ToString());
        return new ElsieRequest(
            method,
            path,
            body: new MemoryStream(bytes),
            contentLength: bytes.Length,
            contentType: $"multipart/form-data; boundary={boundary}");
    }

    [Fact]
    public async Task Module_delegate_Get_binds_route_and_query_and_returns_json()
    {
        await using var sp = BuildModule<DelegateModule>();

        var (status, body, contentType, _) = await SendAsync(
            sp,
            new ElsieRequest("GET", "/m/hello/ada", query: new Dictionary<string, string> { ["times"] = "2" }));

        Assert.Equal(200, status);
        Assert.Contains("\"id\":2", body, StringComparison.Ordinal);
        Assert.Contains("\"name\":\"hi ada\"", body, StringComparison.Ordinal);
        Assert.StartsWith("application/json", contentType, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Module_delegate_Post_binds_json_body()
    {
        await using var sp = BuildModule<DelegateModule>();

        var (status, body, _, _) = await SendAsync(sp, Json("POST", "/m/users", new { name = "bo", age = 3 }));

        Assert.Equal(200, status);
        Assert.Contains("\"name\":\"bo\"", body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AsParameters_record_binds_query_with_defaults()
    {
        await using var sp = BuildModule<DelegateModule>();

        var (status, body, _, _) = await SendAsync(
            sp,
            new ElsieRequest("GET", "/m/items", query: new Dictionary<string, string> { ["q"] = "x" }));

        Assert.Equal(200, status);
        Assert.Contains("\"q\":\"x\"", body, StringComparison.Ordinal);
        Assert.Contains("\"page\":1", body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AsParameters_record_reports_missing_required_value()
    {
        await using var sp = BuildModule<DelegateModule>();

        var (status, body, contentType, _) = await SendAsync(sp, new ElsieRequest("GET", "/m/items"));

        Assert.Equal(400, status);
        Assert.StartsWith("application/problem+json", contentType, StringComparison.Ordinal);
        Assert.Contains("Missing required value", body, StringComparison.Ordinal);
        Assert.Contains("Q", body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AsParameters_runs_registered_validator()
    {
        await using var sp = BuildModule<DelegateModule>(s => s.AddSingleton<IElsieValidator<PagedQuery>, PagedQueryValidator>());

        var (status, body, _, _) = await SendAsync(
            sp,
            new ElsieRequest(
                "GET",
                "/m/items",
                query: new Dictionary<string, string> { ["q"] = "bad" },
                requestServices: sp));

        Assert.Equal(400, status);
        Assert.Contains("Q must not be", body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AsParameters_class_binds_writable_properties()
    {
        await using var sp = BuildModule<DelegateModule>();

        var (status, body, _, _) = await SendAsync(
            sp,
            new ElsieRequest(
                "GET",
                "/m/filter",
                query: new Dictionary<string, string> { ["q"] = "abc", ["page"] = "2" }));

        Assert.Equal(200, status);
        Assert.Contains("\"q\":\"abc\"", body, StringComparison.Ordinal);
        Assert.Contains("\"page\":2", body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ClaimsPrincipal_binds_from_request_principal()
    {
        await using var sp = BuildModule<DelegateModule>();
        var request = new ElsieRequest("GET", "/m/me");
        ElsiePrincipal.SetUser(
            request,
            new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Name, "ada")], "test")));

        var (status, body, _, _) = await SendAsync(sp, request);

        Assert.Equal(200, status);
        Assert.Equal("ada", body);
    }

    [Fact]
    public async Task FromCookie_binds_cookie_value()
    {
        await using var sp = BuildModule<DelegateModule>();
        var request = new ElsieRequest(
            "GET",
            "/m/cookie",
            headers: new Dictionary<string, string> { ["Cookie"] = "a=1; sid=abc123" });

        var (status, body, _, _) = await SendAsync(sp, request);

        Assert.Equal(200, status);
        Assert.Equal("abc123", body);
    }

    [Fact]
    public async Task FormFile_binds_multipart_file_and_form_field()
    {
        await using var sp = BuildModule<DelegateModule>();
        var request = Multipart(
            "POST",
            "/m/upload",
            "b1",
            ("title", null, string.Empty, "Hello"),
            ("file", "note.txt", "text/plain", "file-content"));

        var (status, body, _, _) = await SendAsync(sp, request);

        Assert.Equal(200, status);
        Assert.Equal("Hello:note.txt:file-content", body);
    }

    [Fact]
    public async Task FormFile_collection_binds_all_files_with_same_name()
    {
        await using var sp = BuildModule<DelegateModule>();
        var request = Multipart(
            "POST",
            "/m/upload-many",
            "b2",
            ("files", "a.txt", "text/plain", "one"),
            ("files", "b.txt", "text/plain", "two"));

        var (status, body, _, _) = await SendAsync(sp, request);

        Assert.Equal(200, status);
        Assert.Equal("2", body);
    }

    [Fact]
    public async Task FromForm_fields_bind_urlencoded_body()
    {
        await using var sp = BuildModule<DelegateModule>();
        var bytes = Encoding.UTF8.GetBytes("title=Hi&count=3");
        var request = new ElsieRequest(
            "POST",
            "/m/form",
            body: new MemoryStream(bytes),
            contentLength: bytes.Length,
            contentType: "application/x-www-form-urlencoded");

        var (status, body, _, _) = await SendAsync(sp, request);

        Assert.Equal(200, status);
        Assert.Equal("Hi:3", body);
    }

    [Fact]
    public async Task FormFile_without_multipart_returns_415()
    {
        await using var sp = BuildModule<DelegateModule>();

        var (status, _, contentType, _) = await SendAsync(
            sp,
            Json("POST", "/m/upload", new { title = "x" }));

        Assert.Equal(415, status);
        Assert.StartsWith("application/problem+json", contentType, StringComparison.Ordinal);
    }

    [Fact]
    public async Task FormFile_missing_required_file_returns_400()
    {
        await using var sp = BuildModule<DelegateModule>();
        var request = Multipart("POST", "/m/upload", "b3", ("title", null, string.Empty, "Hello"));

        var (status, body, _, _) = await SendAsync(sp, request);

        Assert.Equal(400, status);
        Assert.Contains("Missing required form file", body, StringComparison.Ordinal);
        Assert.Contains("file", body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Module_group_applies_conventions_and_tags()
    {
        await using var sp = BuildModule<GroupModule>();

        var (status, body, _, response) = await SendAsync(sp, new ElsieRequest("GET", "/api/ping"));

        Assert.Equal(200, status);
        Assert.Equal("pong", body);
        Assert.Equal("1", response.Headers["X-Group"]);

        var route = sp.GetRequiredService<RouteTable>().Routes.Single(r => r.Template == "/api/ping");
        Assert.Contains("Api", route.Tags);
        Assert.NotNull(route.GetMetadata<ElsieAuthorizationRequirements>());
        Assert.Contains("admin", route.GetMetadata<ElsieAuthorizationRequirements>()!.Policies);
    }

    [Fact]
    public async Task RedirectTo_and_CreatedAt_resolve_named_routes()
    {
        await using var sp = BuildModule<GroupModule>();

        var (goStatus, _, _, goResponse) = await SendAsync(sp, new ElsieRequest("GET", "/api/go"));
        var (createdStatus, _, _, createdResponse) = await SendAsync(sp, new ElsieRequest("POST", "/api/created"));

        Assert.Equal(302, goStatus);
        Assert.Equal("/api/ping", goResponse.Headers["Location"]);
        Assert.Equal(201, createdStatus);
        Assert.Equal("/api/ping", createdResponse.Headers["Location"]);
    }

    [Fact]
    public async Task Route_group_short_verbs_chain_and_Group_alias_works()
    {
        await using var sp = BuildEndpoints(app =>
        {
            var api = app.Group("/api").WithTags("Api");
            api.Get("/a", () => "a").Get("/b", () => "b");
        });

        var (aStatus, aBody, _, _) = await SendAsync(sp, new ElsieRequest("GET", "/api/a"));
        var (bStatus, bBody, _, _) = await SendAsync(sp, new ElsieRequest("GET", "/api/b"));

        Assert.Equal(200, aStatus);
        Assert.Equal("a", aBody);
        Assert.Equal(200, bStatus);
        Assert.Equal("b", bBody);

        var routes = sp.GetRequiredService<RouteTable>().Routes;
        Assert.All(routes, r => Assert.Contains("Api", r.Tags));
    }
}
