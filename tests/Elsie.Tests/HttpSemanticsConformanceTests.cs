using System.Text;
using Elsie.Endpoints;
using Elsie.Testing;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Elsie.Tests;

public class HttpSemanticsConformanceTests
{
    public sealed class NegotiateModule : ElsieModule
    {
        public NegotiateModule()
        {
            Get("/item", () => ElsieResults.Negotiate(
                ("application/json", ctx => ctx.Json(new { id = 1 })),
                ("text/plain", _ => ElsieResult.Text("one"))));
            Get("/poco", () => new { id = 2 });
            Get("/conflict", (ElsieContext ctx) =>
                ctx.Problem(409, extensions: new Dictionary<string, object?> { ["code"] = "E42" }));
            Get("/only-get", () => "ok");
        }
    }

    private static ElsieInMemoryHost CreateHost() =>
        ElsieInMemoryHost.Create(s =>
        {
            s.AddElsie(o => o.ScanEntryAssembly = false);
            s.AddElsieModule<NegotiateModule>();
        });

    private static Dictionary<string, string> Accept(string value) =>
        new(StringComparer.OrdinalIgnoreCase) { ["Accept"] = value };

    private static string BodyText(ElsieInMemoryResponse response) =>
        Encoding.UTF8.GetString(response.Body);

    private static string Vary(ElsieInMemoryResponse response) =>
        string.Join(",", response.Headers.GetValues("Vary"));

    [Fact]
    public async Task Accept_q_values_select_best_representation_and_add_vary()
    {
        await using var host = CreateHost();

        var text = await host.SendAsync(
            "GET",
            "/item",
            headers: Accept("text/plain;q=0.9, application/json;q=0.4"));
        Assert.Equal(200, text.StatusCode);
        Assert.Equal("one", BodyText(text));
        Assert.Contains("Accept", Vary(text), StringComparison.OrdinalIgnoreCase);

        var json = await host.SendAsync("GET", "/item", headers: Accept("application/json"));
        Assert.Equal(200, json.StatusCode);
        Assert.Contains("\"id\":1", BodyText(json), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Accept_without_match_returns_406_problem_and_vary()
    {
        await using var host = CreateHost();

        var response = await host.SendAsync("GET", "/item", headers: Accept("text/html"));

        Assert.Equal(406, response.StatusCode);
        Assert.StartsWith("application/problem+json", response.ContentType, StringComparison.Ordinal);
        var body = BodyText(response);
        Assert.Contains("\"type\":\"about:blank\"", body, StringComparison.Ordinal);
        Assert.Contains("\"title\":\"Not Acceptable\"", body, StringComparison.Ordinal);
        Assert.Contains("Accept", Vary(response), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Poco_endpoint_is_406_for_unacceptable_accept_and_200_for_wildcard()
    {
        await using var host = CreateHost();

        var rejected = await host.SendAsync("GET", "/poco", headers: Accept("text/plain"));
        Assert.Equal(406, rejected.StatusCode);

        var wildcard = await host.SendAsync("GET", "/poco", headers: Accept("application/*"));
        Assert.Equal(200, wildcard.StatusCode);
        Assert.Contains("\"id\":2", BodyText(wildcard), StringComparison.Ordinal);
        Assert.Contains("Accept", Vary(wildcard), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Q_zero_excludes_a_media_type()
    {
        await using var host = CreateHost();

        var rejected = await host.SendAsync("GET", "/poco", headers: Accept("application/json;q=0"));
        Assert.Equal(406, rejected.StatusCode);

        var fallback = await host.SendAsync("GET", "/poco", headers: Accept("application/json;q=0, */*;q=0.5"));
        Assert.Equal(200, fallback.StatusCode);
    }

    [Fact]
    public async Task Problem_details_include_type_default_title_instance_and_extensions()
    {
        await using var host = CreateHost();

        var response = await host.SendAsync("GET", "/conflict");

        Assert.Equal(409, response.StatusCode);
        Assert.StartsWith("application/problem+json", response.ContentType, StringComparison.Ordinal);
        var body = BodyText(response);
        Assert.Contains("\"type\":\"about:blank\"", body, StringComparison.Ordinal);
        Assert.Contains("\"title\":\"Conflict\"", body, StringComparison.Ordinal);
        Assert.Contains("\"instance\":\"/conflict\"", body, StringComparison.Ordinal);
        Assert.Contains("\"code\":\"E42\"", body, StringComparison.Ordinal);
    }

    [Fact]
    public void Validation_problem_is_rfc9457_shaped()
    {
        var result = ElsieResult.ValidationProblem(new Dictionary<string, string[]>
        {
            ["Title"] = ["Title is required."]
        });

        Assert.Equal(400, result.StatusCode);
        Assert.Equal("application/problem+json; charset=utf-8", result.ContentType);
        var body = Encoding.UTF8.GetString(result.Body!.Value.Span);
        Assert.Contains("\"type\":\"about:blank\"", body, StringComparison.Ordinal);
        Assert.Contains("\"title\":\"Validation Failed\"", body, StringComparison.Ordinal);
        Assert.Contains("\"errors\":{\"Title\":[\"Title is required.\"]}", body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Unknown_method_is_501_and_wrong_method_is_405_with_allow()
    {
        var services = new ServiceCollection();
        services.AddElsie(o => o.ScanEntryAssembly = false);
        services.AddElsieModule<NegotiateModule>();
        await using var sp = services.BuildServiceProvider();
        var dispatcher = sp.GetRequiredService<ElsieDispatcher>();

        var trace = await dispatcher.DispatchAsync(new ElsieRequest("TRACE", "/only-get"));
        Assert.Equal(ElsieDispatchStatus.NotImplemented, trace.Status);
        var traceResponse = ElsieHttpResponse.FromDispatch(trace)!;
        Assert.Equal(501, traceResponse.StatusCode);
        Assert.Equal("application/problem+json; charset=utf-8", traceResponse.ContentType);

        var brew = await dispatcher.DispatchAsync(new ElsieRequest("BREW", "/missing"));
        Assert.Equal(ElsieDispatchStatus.NotImplemented, brew.Status);

        var post = await dispatcher.DispatchAsync(new ElsieRequest("POST", "/only-get"));
        Assert.Equal(ElsieDispatchStatus.MethodNotAllowed, post.Status);
        var postResponse = ElsieHttpResponse.FromDispatch(post)!;
        Assert.Equal(405, postResponse.StatusCode);
        Assert.Contains("GET", postResponse.Headers["Allow"], StringComparison.Ordinal);
        Assert.Contains("HEAD", postResponse.Headers["Allow"], StringComparison.Ordinal);
    }
}
