using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Text;
using Microsoft.Extensions.Logging;
using Xunit;

namespace Elsie.Web.Tests;

public class ObservabilityTests
{
    private sealed record CapturedLog(
        string Category,
        LogLevel Level,
        string Message,
        IReadOnlyDictionary<string, object?> Fields,
        IReadOnlyList<IReadOnlyDictionary<string, object?>> Scopes);

    private sealed class CapturingLoggerProvider : ILoggerProvider
    {
        public ConcurrentQueue<CapturedLog> Entries { get; } = new();

        public ILogger CreateLogger(string categoryName) => new CapturingLogger(this, categoryName);

        public void Dispose()
        {
        }

        private sealed class CapturingLogger : ILogger
        {
            private readonly CapturingLoggerProvider _provider;
            private readonly string _category;
            private readonly List<IReadOnlyDictionary<string, object?>> _scopes = [];

            public CapturingLogger(CapturingLoggerProvider provider, string category)
            {
                _provider = provider;
                _category = category;
            }

            public IDisposable? BeginScope<TState>(TState state) where TState : notnull
            {
                var fields = ToFields(state);
                _scopes.Add(fields);
                return new ScopeHandle(_scopes, fields);
            }

            public bool IsEnabled(LogLevel logLevel) => logLevel != LogLevel.None;

            public void Log<TState>(
                LogLevel logLevel,
                EventId eventId,
                TState state,
                Exception? exception,
                Func<TState, Exception?, string> formatter)
            {
                _provider.Entries.Enqueue(new CapturedLog(
                    _category,
                    logLevel,
                    formatter(state, exception),
                    ToFields(state),
                    _scopes.ToArray()));
            }

            private static IReadOnlyDictionary<string, object?> ToFields(object? state)
            {
                var map = new Dictionary<string, object?>(StringComparer.Ordinal);
                if (state is IEnumerable<KeyValuePair<string, object?>> pairs)
                {
                    foreach (var pair in pairs)
                    {
                        map[pair.Key] = pair.Value;
                    }
                }

                return map;
            }

            private sealed class ScopeHandle : IDisposable
            {
                private readonly List<IReadOnlyDictionary<string, object?>> _scopes;
                private readonly IReadOnlyDictionary<string, object?> _fields;

                public ScopeHandle(List<IReadOnlyDictionary<string, object?>> scopes, IReadOnlyDictionary<string, object?> fields)
                {
                    _scopes = scopes;
                    _fields = fields;
                }

                public void Dispose()
                {
                    _scopes.Remove(_fields);
                }
            }
        }
    }

    private static ILoggerFactory CreateLoggerFactory(CapturingLoggerProvider provider) =>
        LoggerFactory.Create(b =>
        {
            b.SetMinimumLevel(LogLevel.Trace);
            b.AddProvider(provider);
        });

    private static IReadOnlyList<CapturedLog> HttpLogs(CapturingLoggerProvider provider) =>
        provider.Entries
            .Where(e => e.Category == "Elsie.Request" && e.Message.StartsWith("HTTP ", StringComparison.Ordinal))
            .ToArray();

    [Fact]
    public async Task Request_log_has_scope_and_completion_fields_without_secrets_or_raw_paths()
    {
        var provider = new CapturingLoggerProvider();
        using var factory = CreateLoggerFactory(provider);
        using var listener = new ActivityListener
        {
            ShouldListenTo = s => s.Name == "Elsie",
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
            SampleUsingParentId = (ref ActivityCreationOptions<string> _) => ActivitySamplingResult.AllDataAndRecorded
        };
        ActivitySource.AddActivityListener(listener);

        await using var server = await ElsieApp.Create()
            .QuietConsole(false)
            .Listen(IPAddress.Loopback, 0)
            .EnvironmentName("Development")
            .Logging(factory)
            .Configure(o => o.ScanEntryAssembly = false)
            .Post("/items/{id}", (string id, ElsieContext ctx) =>
                ElsieResult.Text("response-body-secret"))
            .StartAsync();

        using var client = server.CreateClient();
        using var req = new HttpRequestMessage(HttpMethod.Post, "/items/42?token=query-secret");
        req.Headers.TryAddWithoutValidation("Authorization", "Bearer header-secret");
        req.Headers.TryAddWithoutValidation("X-Custom", "header-value");
        req.Content = new StringContent("request-body-secret", Encoding.UTF8, "text/plain");
        using var res = await client.SendAsync(req);
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Equal("response-body-secret", await res.Content.ReadAsStringAsync());

        var log = Assert.Single(HttpLogs(provider));
        Assert.Equal(LogLevel.Information, log.Level);
        Assert.Contains("POST", log.Message, StringComparison.Ordinal);
        Assert.Contains("/items/{id}", log.Message, StringComparison.Ordinal);
        Assert.Contains("200", log.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("/items/42", log.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("query-secret", log.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("header-secret", log.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("request-body-secret", log.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("response-body-secret", log.Message, StringComparison.Ordinal);

        Assert.Equal("POST", log.Fields["Method"]);
        Assert.Equal("/items/{id}", log.Fields["Route"]);
        Assert.Equal("200", Convert.ToString(log.Fields["StatusCode"]));
        Assert.True(Convert.ToDouble(log.Fields["DurationMs"]) >= 0);
        Assert.True(Convert.ToInt32(log.Fields["ResponseBytes"]) > 0);
        Assert.False(string.IsNullOrWhiteSpace(Convert.ToString(log.Fields["RequestId"])));

        var scope = Assert.Single(log.Scopes);
        Assert.Equal("POST", scope["Method"]);
        Assert.Equal("/items/{id}", scope["Route"]);
        Assert.False(string.IsNullOrWhiteSpace(Convert.ToString(scope["RequestId"])));
        Assert.False(string.IsNullOrWhiteSpace(Convert.ToString(scope["TraceId"])));
        Assert.Equal(Convert.ToString(scope["RequestId"]), Convert.ToString(log.Fields["RequestId"]));
        Assert.Equal(Convert.ToString(scope["TraceId"]), Convert.ToString(log.Fields["TraceId"]));
    }

    [Fact]
    public async Task Access_log_can_be_disabled_and_uses_slow_warning_level()
    {
        var provider = new CapturingLoggerProvider();
        using var factory = CreateLoggerFactory(provider);

        await using (var server = await ElsieApp.Create()
            .QuietConsole(false)
            .Listen(IPAddress.Loopback, 0)
            .EnvironmentName("Development")
            .Logging(factory)
            .Server(o => o.RequestLog.Enabled = false)
            .Configure(o => o.ScanEntryAssembly = false)
            .Get("/off", () => "ok")
            .StartAsync())
        {
            using var client = server.CreateClient();
            Assert.Equal("ok", await client.GetStringAsync("/off"));
        }

        Assert.Empty(HttpLogs(provider));

        await using (var server = await ElsieApp.Create()
            .QuietConsole(false)
            .Listen(IPAddress.Loopback, 0)
            .EnvironmentName("Development")
            .Logging(factory)
            .Server(o =>
            {
                o.RequestLog.MinimumLevel = LogLevel.Warning;
                o.RequestLog.SlowRequestWarningThreshold = null;
            })
            .Configure(o => o.ScanEntryAssembly = false)
            .Get("/quiet", () => "ok")
            .StartAsync())
        {
            using var client = server.CreateClient();
            Assert.Equal("ok", await client.GetStringAsync("/quiet"));
        }

        Assert.Empty(HttpLogs(provider));

        await using (var server = await ElsieApp.Create()
            .QuietConsole(false)
            .Listen(IPAddress.Loopback, 0)
            .EnvironmentName("Development")
            .Logging(factory)
            .Server(o =>
            {
                o.RequestLog.MinimumLevel = LogLevel.Information;
                o.RequestLog.SlowRequestWarningThreshold = TimeSpan.FromMilliseconds(1);
            })
            .Configure(o => o.ScanEntryAssembly = false)
            .Get("/slow", async () =>
            {
                await Task.Delay(20);
                return "ok";
            })
            .StartAsync())
        {
            using var client = server.CreateClient();
            Assert.Equal("ok", await client.GetStringAsync("/slow"));
        }

        var slow = Assert.Single(HttpLogs(provider));
        Assert.Equal(LogLevel.Warning, slow.Level);
        Assert.Equal("/slow", slow.Fields["Route"]);
        Assert.Equal("200", Convert.ToString(slow.Fields["StatusCode"]));
    }

    [Fact]
    public async Task Access_log_optional_query_and_headers_redact_sensitive_headers()
    {
        var provider = new CapturingLoggerProvider();
        using var factory = CreateLoggerFactory(provider);

        await using var server = await ElsieApp.Create()
            .QuietConsole(false)
            .Listen(IPAddress.Loopback, 0)
            .EnvironmentName("Development")
            .Logging(factory)
            .Server(o =>
            {
                o.RequestLog.IncludeQueryString = true;
                o.RequestLog.IncludeHeaders = true;
            })
            .Configure(o => o.ScanEntryAssembly = false)
            .Get("/q", () => "ok")
            .StartAsync();

        using var client = server.CreateClient();
        using var req = new HttpRequestMessage(HttpMethod.Get, "/q?token=visible-query");
        req.Headers.TryAddWithoutValidation("Authorization", "Bearer header-secret");
        req.Headers.TryAddWithoutValidation("X-Custom", "custom-value");
        using var res = await client.SendAsync(req);
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);

        var log = Assert.Single(HttpLogs(provider));
        Assert.Contains("visible-query", log.Message, StringComparison.Ordinal);
        Assert.Contains("X-Custom=custom-value", log.Message, StringComparison.Ordinal);
        Assert.Contains("Authorization=[redacted]", log.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("header-secret", log.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Request_id_is_generated_and_echoed_by_default()
    {
        await using var server = await ElsieApp.Create()
            .QuietConsole(false)
            .Listen(IPAddress.Loopback, 0)
            .EnvironmentName("Development")
            .Configure(o => o.ScanEntryAssembly = false)
            .Get("/id", (ElsieContext ctx) => ctx.Request.TraceIdentifier ?? "missing")
            .StartAsync();
        using var client = server.CreateClient();

        using var res = await client.GetAsync("/id");
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        var body = await res.Content.ReadAsStringAsync();
        var header = res.Headers.GetValues("X-Request-Id").Single();
        Assert.False(string.IsNullOrWhiteSpace(header));
        Assert.Equal(header, body);
    }

    [Fact]
    public async Task Request_id_header_name_can_be_configured()
    {
        await using var server = await ElsieApp.Create()
            .QuietConsole(false)
            .Listen(IPAddress.Loopback, 0)
            .EnvironmentName("Development")
            .Server(o => o.RequestId.HeaderName = "X-Correlation-Id")
            .Configure(o => o.ScanEntryAssembly = false)
            .Get("/id", (ElsieContext ctx) => ctx.Request.TraceIdentifier ?? "missing")
            .StartAsync();
        using var client = server.CreateClient();

        using var req = new HttpRequestMessage(HttpMethod.Get, "/id");
        req.Headers.TryAddWithoutValidation("X-Correlation-Id", "corr-123");
        req.Headers.TryAddWithoutValidation("X-Request-Id", "ignored-id");
        using var res = await client.SendAsync(req);
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Equal("corr-123", res.Headers.GetValues("X-Correlation-Id").Single());
        Assert.False(res.Headers.Contains("X-Request-Id"));
        Assert.Equal("corr-123", await res.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Request_id_can_ignore_incoming_header_and_generate_new()
    {
        await using var server = await ElsieApp.Create()
            .QuietConsole(false)
            .Listen(IPAddress.Loopback, 0)
            .EnvironmentName("Development")
            .Server(o =>
            {
                o.RequestId.HeaderName = "X-Trace-Id";
                o.RequestId.AcceptIncomingHeader = false;
            })
            .Configure(o => o.ScanEntryAssembly = false)
            .Get("/id", (ElsieContext ctx) => ctx.Request.TraceIdentifier ?? "missing")
            .StartAsync();
        using var client = server.CreateClient();

        using var req = new HttpRequestMessage(HttpMethod.Get, "/id");
        req.Headers.TryAddWithoutValidation("X-Trace-Id", "incoming-123");
        using var res = await client.SendAsync(req);
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        var echoed = res.Headers.GetValues("X-Trace-Id").Single();
        Assert.NotEqual("incoming-123", echoed);
        Assert.False(string.IsNullOrWhiteSpace(echoed));
        Assert.Equal(echoed, await res.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Request_id_is_echoed_even_when_handler_sets_a_different_header()
    {
        await using var server = await ElsieApp.Create()
            .QuietConsole(false)
            .Listen(IPAddress.Loopback, 0)
            .EnvironmentName("Development")
            .Configure(o => o.ScanEntryAssembly = false)
            .Get("/id", (ElsieContext ctx) =>
            {
                ctx.Response.Headers["X-Request-Id"] = "handler-value";
                return ElsieResult.Text("ok");
            })
            .StartAsync();
        using var client = server.CreateClient();

        using var req = new HttpRequestMessage(HttpMethod.Get, "/id");
        req.Headers.TryAddWithoutValidation("X-Request-Id", "req-456");
        using var res = await client.SendAsync(req);
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Equal("req-456", res.Headers.GetValues("X-Request-Id").Single());
    }
}
