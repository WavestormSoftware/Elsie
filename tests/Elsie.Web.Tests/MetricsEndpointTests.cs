using System.Net;
using System.Net.Http.Headers;
using Elsie.Web;
using Xunit;

namespace Elsie.Web.Tests;

public class MetricsEndpointTests
{
    [Fact]
    public async Task Metrics_endpoint_serves_prometheus_text_in_development()
    {
        await using var server = await ElsieApp.Create()
            .QuietConsole(false)
            .Listen(IPAddress.Loopback, 0)
            .EnvironmentName("Development")
            .Configure(o => o.ScanEntryAssembly = false)
            .Get("/ping", () => "pong")
            .Metrics("/metrics")
            .StartAsync();
        using var client = server.CreateClient();

        using var ping = await client.GetAsync("/ping");
        Assert.Equal(HttpStatusCode.OK, ping.StatusCode);

        using var metrics = await client.GetAsync("/metrics");
        Assert.Equal(HttpStatusCode.OK, metrics.StatusCode);
        Assert.Equal("text/plain", metrics.Content.Headers.ContentType?.MediaType);
        var body = await metrics.Content.ReadAsStringAsync();
        Assert.Contains("# TYPE elsie_requests_total counter", body, StringComparison.Ordinal);
        Assert.Contains("elsie_requests_total", body, StringComparison.Ordinal);
        Assert.Contains("elsie_http_server_request_duration_count", body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Metrics_endpoint_is_hidden_in_production_without_guard()
    {
        await using var server = await ElsieApp.Create()
            .QuietConsole(false)
            .Listen(IPAddress.Loopback, 0)
            .EnvironmentName("Production")
            .Configure(o => o.ScanEntryAssembly = false)
            .Metrics("/metrics")
            .StartAsync();
        using var client = server.CreateClient();

        using var res = await client.GetAsync("/metrics");
        Assert.Equal(HttpStatusCode.NotFound, res.StatusCode);
        Assert.DoesNotContain("elsie_requests_total", await res.Content.ReadAsStringAsync(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Metrics_endpoint_requires_bearer_token_in_production()
    {
        await using var server = await ElsieApp.Create()
            .QuietConsole(false)
            .Listen(IPAddress.Loopback, 0)
            .EnvironmentName("Production")
            .Configure(o => o.ScanEntryAssembly = false)
            .Metrics("/metrics", o => o.BearerToken = "metrics-secret-token")
            .StartAsync();
        using var client = server.CreateClient();

        using var missing = await client.GetAsync("/metrics");
        Assert.Equal(HttpStatusCode.Unauthorized, missing.StatusCode);
        Assert.Contains("Bearer", missing.Headers.WwwAuthenticate.ToString(), StringComparison.OrdinalIgnoreCase);

        using var wrongReq = new HttpRequestMessage(HttpMethod.Get, "/metrics");
        wrongReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", "wrong");
        using var wrong = await client.SendAsync(wrongReq);
        Assert.Equal(HttpStatusCode.Unauthorized, wrong.StatusCode);

        using var okReq = new HttpRequestMessage(HttpMethod.Get, "/metrics");
        okReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", "metrics-secret-token");
        using var ok = await client.SendAsync(okReq);
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        Assert.Contains("elsie_requests_total", await ok.Content.ReadAsStringAsync(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Metrics_endpoint_supports_predicate_allow_list()
    {
        await using var server = await ElsieApp.Create()
            .QuietConsole(false)
            .Listen(IPAddress.Loopback, 0)
            .EnvironmentName("Production")
            .Configure(o => o.ScanEntryAssembly = false)
            .Metrics("/metrics", o => o.AllowPredicate = ctx =>
                string.Equals(ctx.Request.GetHeader("X-Internal"), "yes", StringComparison.Ordinal))
            .StartAsync();
        using var client = server.CreateClient();

        using var denied = await client.GetAsync("/metrics");
        Assert.Equal(HttpStatusCode.NotFound, denied.StatusCode);

        using var req = new HttpRequestMessage(HttpMethod.Get, "/metrics");
        req.Headers.TryAddWithoutValidation("X-Internal", "yes");
        using var ok = await client.SendAsync(req);
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
    }

    [Fact]
    public async Task Metrics_endpoint_allows_explicit_anonymous_opt_in()
    {
        await using var server = await ElsieApp.Create()
            .QuietConsole(false)
            .Listen(IPAddress.Loopback, 0)
            .EnvironmentName("Production")
            .Configure(o => o.ScanEntryAssembly = false)
            .Metrics("/metrics", o => o.AllowAnonymous = true)
            .StartAsync();
        using var client = server.CreateClient();

        using var res = await client.GetAsync("/metrics");
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
    }
}
