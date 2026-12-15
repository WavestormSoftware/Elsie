using System.Net;
using Elsie.Web;
using Xunit;

namespace Elsie.Web.Tests;

public class MetricsEndpointTests
{
    [Fact]
    public async Task Metrics_endpoint_serves_prometheus_text()
    {
        await using var server = await ElsieApp.Create()
            .QuietConsole(false)
            .Listen(IPAddress.Loopback, 0)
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
}
