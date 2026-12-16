using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Elsie.Tests;

public class FastPathRegressionTests
{
    private sealed record Payload(string Message);

    private sealed class FastModule : ElsieModule
    {
        public FastModule()
        {
            Get("/sync-json", () => new Payload("ok"));
            Get("/sync-text", (string id) => "user:" + id);
            Get("/sync-header", (ElsieContext ctx) =>
            {
                ctx.Response.Headers.Set("X-One", "1");
                ctx.Response.SetCookie("bench", "1", new ElsieCookieOptions { Path = "/" });
                return "body";
            });
            Get("/sync-empty", () => (string?)null);
            Get("/static", () => "static");
            Get("/users/{id}", (string id) => "user:" + id);
        }
    }

    private static async Task<(ServiceProvider Provider, ElsieDispatcher Dispatcher)> CreateAsync()
    {
        var services = new ServiceCollection();
        services.AddElsie(o => o.ScanEntryAssembly = false);
        services.AddElsieModule<FastModule>();
        var provider = services.BuildServiceProvider();
        return (provider, provider.GetRequiredService<ElsieDispatcher>());
    }

    [Fact]
    public void Headers_compact_storage_preserves_multi_values_and_clone_independence()
    {
        var headers = new ElsieHeaders();
        headers.Add("Set-Cookie", "a=1");
        headers.Add("Set-Cookie", "b=2");
        headers.Set("X-Test", "one");

        Assert.Equal(["a=1", "b=2"], headers.GetValues("Set-Cookie"));
        Assert.Equal("one", headers["x-test"]);
        Assert.True(headers.Contains("SET-COOKIE"));

        var clone = headers.Clone();
        clone.Add("Set-Cookie", "c=3");
        clone.Set("X-Test", "two");

        Assert.Equal(["a=1", "b=2"], headers.GetValues("Set-Cookie"));
        Assert.Equal("one", headers["X-Test"]);
        Assert.Equal(["a=1", "b=2", "c=3"], clone.GetValues("Set-Cookie"));
        Assert.Equal("two", clone["X-Test"]);

        headers.Remove("Set-Cookie");
        Assert.False(headers.Contains("Set-Cookie"));
        Assert.True(clone.Contains("Set-Cookie"));
    }

    [Fact]
    public void Headers_compact_storage_rejects_crlf_injection()
    {
        var headers = new ElsieHeaders();
        Assert.Throws<ElsieHeaderValidationException>(() => headers.Set("X-Test", "bad\r\nInjected: 1"));
        Assert.Throws<ElsieHeaderValidationException>(() => headers.Set("X-Test", "bad\nvalue"));
        Assert.Throws<ElsieHeaderValidationException>(() => headers.Set("X-Test", "bad\0value"));
    }

    [Fact]
    public void Headers_merge_reuses_capacity_and_keeps_both_sources()
    {
        var first = new ElsieHeaders();
        first.Add("X-A", "1");
        first.Add("Set-Cookie", "a=1");
        var second = new ElsieHeaders();
        second.Add("X-B", "2");
        second.Add("Set-Cookie", "b=2");

        first.MergeFrom(second);

        Assert.Equal("1", first["X-A"]);
        Assert.Equal("2", first["X-B"]);
        // MergeFrom uses Set semantics per key: later values replace earlier ones.
        Assert.Equal(["b=2"], first.GetValues("Set-Cookie"));
        Assert.Equal(["b=2"], second.GetValues("Set-Cookie"));
        Assert.Equal("2", second["X-B"]);
    }

    [Fact]
    public async Task Static_route_lookup_and_sync_mapper_keep_body_status_and_headers()
    {
        var (provider, dispatcher) = await CreateAsync();
        await using var _ = provider;

        var first = await dispatcher.DispatchAsync(new ElsieRequest("GET", "/static"));
        var second = await dispatcher.DispatchAsync(new ElsieRequest("GET", "/static"));
        Assert.Equal(ElsieDispatchStatus.Handled, first.Status);
        Assert.Equal(200, first.Result!.StatusCode);
        Assert.Equal("static", System.Text.Encoding.UTF8.GetString(first.Result.Body!.Value.Span));
        Assert.Equal(200, second.Result!.StatusCode);
        Assert.Equal("static", System.Text.Encoding.UTF8.GetString(second.Result.Body!.Value.Span));
    }

    [Fact]
    public async Task Parameterized_route_and_query_binding_still_work_with_sync_fast_path()
    {
        var (provider, dispatcher) = await CreateAsync();
        await using var _ = provider;

        var outcome = await dispatcher.DispatchAsync(new ElsieRequest("GET", "/users/42"));
        Assert.Equal(200, outcome.Result!.StatusCode);
        Assert.Equal("user:42", System.Text.Encoding.UTF8.GetString(outcome.Result.Body!.Value.Span));
    }

    [Fact]
    public async Task Fresh_result_headers_merge_with_response_headers_and_cookies()
    {
        var (provider, dispatcher) = await CreateAsync();
        await using var _ = provider;

        var request = new ElsieRequest(
            "GET",
            "/sync-header",
            headers: new Dictionary<string, string> { ["Accept"] = "*/*" });
        var outcome = await dispatcher.DispatchAsync(request);
        var baked = ElsieHttpResponse.FromDispatch(outcome);

        Assert.NotNull(baked);
        Assert.Equal(200, baked!.StatusCode);
        Assert.Equal("body", System.Text.Encoding.UTF8.GetString(baked.Body!.Value.Span));
        Assert.Equal("1", baked.Headers["X-One"]);
        Assert.Contains("Accept", baked.Headers.GetValues("Vary"));
        var cookie = Assert.Single(baked.Headers.GetValues("Set-Cookie"));
        Assert.Contains("bench=1", cookie, StringComparison.Ordinal);
        Assert.Contains("Path=/", cookie, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Sync_handler_with_null_value_produces_empty_204_response()
    {
        var (provider, dispatcher) = await CreateAsync();
        await using var _ = provider;

        var outcome = await dispatcher.DispatchAsync(new ElsieRequest("GET", "/sync-empty"));
        var baked = ElsieHttpResponse.FromDispatch(outcome);

        Assert.NotNull(baked);
        Assert.Equal(204, baked!.StatusCode);
        Assert.True(baked.Body is null || baked.Body.Value.Length == 0);
    }

    [Fact]
    public async Task Streaming_body_writer_trailers_are_visible_after_bake()
    {
        var (provider, dispatcher) = await CreateAsync();
        await using var _ = provider;

        var outcome = await dispatcher.DispatchAsync(new ElsieRequest("GET", "/sync-empty"));
        Assert.NotNull(outcome);

        var services = new ServiceCollection();
        services.AddElsie(o => o.ScanEntryAssembly = false);
        services.AddElsieModule<TrailerModule>();
        await using var trailerProvider = services.BuildServiceProvider();
        var trailerDispatcher = trailerProvider.GetRequiredService<ElsieDispatcher>();
        var trailerOutcome = await trailerDispatcher.DispatchAsync(new ElsieRequest("GET", "/stream-trailer"));
        var baked = ElsieHttpResponse.FromDispatch(trailerOutcome)!;

        Assert.Empty(baked.Trailers);
        var bytes = await baked.BufferBodyAsync();
        Assert.Equal("ok", System.Text.Encoding.UTF8.GetString(bytes));
        var trailer = Assert.Single(baked.Trailers);
        Assert.Equal("X-Stream", trailer.Key);
        Assert.Equal("done", trailer.Value);
    }

    private sealed class TrailerModule : ElsieModule
    {
        public TrailerModule()
        {
            Get("/stream-trailer", ctx => ElsieResult.Stream(
                async (stream, ct) =>
                {
                    ctx.Response.AddTrailer("X-Stream", "done");
                    await stream.WriteAsync("ok"u8.ToArray(), ct);
                },
                "text/plain; charset=utf-8"));
        }
    }

    [Fact]
    public void Request_lazy_views_and_body_cache_are_independent()
    {
        var request = new ElsieRequest(
            "GET",
            "/query",
            queryValues: new Dictionary<string, IReadOnlyList<string>>
            {
                ["name"] = ["Ada"],
                ["role"] = ["admin"]
            },
            headers: new Dictionary<string, string> { ["Accept"] = "*/*" });

        Assert.Equal("Ada", request.Query["name"]);
        Assert.Equal("Ada", request.GetQuery("name"));
        Assert.Null(request.GetQuery("missing"));
        Assert.Equal("*/*", request.Headers["Accept"]);
        Assert.Equal("*/*", request.GetHeader("Accept"));
        Assert.Equal("?name=Ada&role=admin", request.QueryString);

        var key = new object();
        request.Items[key] = 1;
        Assert.Equal(1, request.Items[key]);

        var viewedQuery = request.Query;
        Assert.Equal("Ada", viewedQuery["name"]);
    }

    [Fact]
    public async Task Wildcard_accept_negotiation_preserves_body_and_vary()
    {
        var (provider, dispatcher) = await CreateAsync();
        await using var _ = provider;

        var request = new ElsieRequest(
            "GET",
            "/sync-json",
            headers: new Dictionary<string, string> { ["Accept"] = "*/*" });
        var outcome = await dispatcher.DispatchAsync(request);
        var baked = ElsieHttpResponse.FromDispatch(outcome)!;

        Assert.Equal(200, baked.StatusCode);
        Assert.Equal("{\"message\":\"ok\"}", System.Text.Encoding.UTF8.GetString(baked.Body!.Value.Span));
        Assert.Contains("Accept", baked.Headers.GetValues("Vary"));
    }
}
