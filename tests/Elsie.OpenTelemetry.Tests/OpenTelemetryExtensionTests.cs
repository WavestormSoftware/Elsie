using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using Elsie.OpenTelemetry;
using Elsie.Web;
using OpenTelemetry;
using OpenTelemetry.Metrics;
using OpenTelemetry.Trace;
using Xunit;

namespace Elsie.OpenTelemetry.Tests;

public class OpenTelemetryExtensionTests
{
    private sealed class CapturingActivityProcessor : BaseProcessor<Activity>
    {
        public ConcurrentQueue<Activity> Ended { get; } = new();

        public override void OnEnd(Activity data) => Ended.Enqueue(data);
    }

    private sealed class CapturingMetricExporter : BaseExporter<Metric>
    {
        public ConcurrentQueue<Metric> Exported { get; } = new();

        public override ExportResult Export(in Batch<Metric> batch)
        {
            foreach (var metric in batch)
            {
                Exported.Enqueue(metric);
            }

            return ExportResult.Success;
        }
    }

    [Fact]
    public async Task Spans_use_route_template_tags_duration_and_exception_events()
    {
        var processor = new CapturingActivityProcessor();
        var exporter = new CapturingMetricExporter();
        var reader = new BaseExportingMetricReader(exporter);

        await using var server = await ElsieApp.Create()
            .QuietConsole(false)
            .Listen(IPAddress.Loopback, 0)
            .EnvironmentName("Development")
            .OpenTelemetry(o =>
            {
                o.ConfigureTracing = b => b.AddProcessor(processor);
                o.ConfigureMetrics = b => b.AddReader(reader);
            })
            .Configure(o => o.ScanEntryAssembly = false)
            .Get("/users/{id}", () => "ok")
            .Get("/boom", Boom)
            .StartAsync();

        using var client = server.CreateClient();
        using (var res = await client.GetAsync("/users/secret-123?token=query-secret"))
        {
            Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        }

        var span = processor.Ended.FirstOrDefault(a =>
            a.DisplayName == "GET /users/{id}");
        Assert.NotNull(span);
        Assert.Equal("GET", span!.GetTagItem("http.method"));
        Assert.Equal("/users/{id}", span.GetTagItem("http.route"));
        Assert.Equal(200, Convert.ToInt32(span.GetTagItem("http.status_code")));
        Assert.True(Convert.ToDouble(span.GetTagItem("elsie.duration_ms")) >= 0);
        Assert.All(span.Tags, tag =>
        {
            var value = tag.Value?.ToString() ?? string.Empty;
            Assert.DoesNotContain("secret-123", value, StringComparison.Ordinal);
            Assert.DoesNotContain("query-secret", value, StringComparison.Ordinal);
        });
        Assert.Equal("GET /users/{id}", span.DisplayName);

        using (var boom = await client.GetAsync("/boom"))
        {
            Assert.Equal(HttpStatusCode.InternalServerError, boom.StatusCode);
        }

        var errorSpan = processor.Ended.FirstOrDefault(a =>
            a.DisplayName == "GET /boom");
        Assert.NotNull(errorSpan);
        Assert.Equal(500, Convert.ToInt32(errorSpan!.GetTagItem("http.status_code")));
        Assert.Equal(ActivityStatusCode.Error, errorSpan.Status);
        var exceptionEvent = Assert.Single(errorSpan.Events, e => e.Name == "exception");
        Assert.Contains(
            "InvalidOperationException",
            Convert.ToString(exceptionEvent.Tags!.First(t => t.Key == "exception.type").Value),
            StringComparison.Ordinal);

        reader.Collect(1000);
        var metricNames = exporter.Exported.Select(m => m.Name).ToArray();
        Assert.Contains("elsie.requests_total", metricNames);
        Assert.Contains("elsie.http.server.request.duration", metricNames);
        Assert.Contains("elsie.active_requests", metricNames);

        var durationMetric = exporter.Exported.First(m => m.Name == "elsie.http.server.request.duration");
        var routeTags = new List<string?>();
        foreach (var point in durationMetric.GetMetricPoints())
        {
            foreach (var tag in point.Tags)
            {
                if (tag.Key == "route")
                {
                    routeTags.Add(tag.Value?.ToString());
                }
            }
        }

        Assert.Contains("/users/{id}", routeTags);
        Assert.DoesNotContain(routeTags, r => r is not null && r.Contains("secret-123", StringComparison.Ordinal));
    }

    private static ElsieResult Boom(ElsieContext _) =>
        throw new InvalidOperationException("boom-secret");

    [Fact]
    public async Task OpenTelemetry_works_with_no_exporter_configured()
    {
        await using var server = await ElsieApp.Create()
            .QuietConsole(false)
            .Listen(IPAddress.Loopback, 0)
            .EnvironmentName("Development")
            .OpenTelemetry()
            .Configure(o => o.ScanEntryAssembly = false)
            .Get("/ping", () => "pong")
            .StartAsync();

        using var client = server.CreateClient();
        Assert.Equal("pong", await client.GetStringAsync("/ping"));
    }
}
