using System.Net;
using System.Net.Sockets;
using System.Text;
using Elsie.Testing;
using Elsie.Web.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Xunit;

namespace Elsie.Web.Tests;

public class DevelopmentExperienceTests
{
    private sealed class DevModule : ElsieModule
    {
        public DevModule()
        {
            Get("/boom", _ => ThrowBoom()).Named("boom-endpoint");
            Get("/inner", _ => throw new InvalidOperationException(
                "outer-inner-marker",
                new ArgumentException("middle-inner-marker", new FormatException("deepest-inner-marker"))));
            Get("/source", _ =>
            {
                ThrowSourceMarker();
                return ElsieResult.Text("never");
            });
            Get("/files/{*path}", _ => ThrowBoom());
            Get("/ping", () => ElsieResult.Text("pong"));
            Post("/submit", () => ElsieResult.Text("ok"));
        }

        private static ElsieResult ThrowBoom() =>
            throw new InvalidOperationException("dev-page-boom-marker");

        private static void ThrowSourceMarker()
        {
            // SOURCE_SNIPPET_MARKER
            throw new InvalidOperationException("source-snippet-boom");
        }
    }

    private sealed class EmptyModule : ElsieModule
    {
    }

    private sealed class ThrowingAttacher : IElsiePrincipalAttacher
    {
        public Task AttachAsync(ElsieRequest request, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("early-attacher-boom");
    }

    private sealed record LogEntry(string Category, LogLevel Level, string Message);

    private sealed class CapturingLoggerProvider : ILoggerProvider
    {
        public List<LogEntry> Entries { get; } = new();

        public ILogger CreateLogger(string categoryName) => new CapturingLogger(this, categoryName);

        public void Dispose()
        {
        }

        private sealed class CapturingLogger(CapturingLoggerProvider owner, string category) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
            public bool IsEnabled(LogLevel logLevel) => logLevel != LogLevel.None;

            public void Log<TState>(
                LogLevel logLevel,
                EventId eventId,
                TState state,
                Exception? exception,
                Func<TState, Exception?, string> formatter)
            {
                lock (owner.Entries)
                {
                    owner.Entries.Add(new LogEntry(category, logLevel, formatter(state, exception)));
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

    private static async Task<ElsieTestServer> StartAsync(
        Action<ElsieApp> configure,
        IConfiguration? configuration = null,
        ILoggerFactory? loggerFactory = null,
        Action<IServiceCollection>? services = null,
        string environment = "Development")
    {
        var app = ElsieApp.Create()
            .QuietConsole(false)
            .Listen(IPAddress.Loopback, 0)
            .EnvironmentName(environment);

        if (loggerFactory is not null)
        {
            app.Logging(loggerFactory);
        }

        if (configuration is not null)
        {
            app.Configure(configuration);
        }

        app.Configure(o => o.ScanEntryAssembly = false);
        if (services is not null)
        {
            app.Services(services);
        }

        configure(app);
        return await app.StartAsync();
    }

    [Fact]
    public async Task Development_renders_rich_page_with_request_route_endpoint_and_redacted_headers()
    {
        await using var server = await StartAsync(app => app.Module<DevModule>());
        using var client = server.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/boom?q=visible-query");
        request.Headers.TryAddWithoutValidation("Authorization", "Bearer secret-auth-value");
        request.Headers.TryAddWithoutValidation("Cookie", "session=secret-cookie-value");
        request.Headers.TryAddWithoutValidation("X-Api-Key", "secret-api-key-value");
        request.Headers.TryAddWithoutValidation("X-Auth-Token", "secret-auth-token-value");
        request.Headers.TryAddWithoutValidation("X-Custom", "visible-header-value");
        request.Headers.TryAddWithoutValidation("X-Request-Id", "req-dev-page-1");

        using var response = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.Contains("text/html", response.Content.Headers.ContentType?.ToString() ?? string.Empty, StringComparison.OrdinalIgnoreCase);
        var body = await response.Content.ReadAsStringAsync();

        Assert.Contains("This page only appears in Development", body, StringComparison.Ordinal);
        Assert.Contains("InvalidOperationException", body, StringComparison.Ordinal);
        Assert.Contains("dev-page-boom-marker", body, StringComparison.Ordinal);
        Assert.Contains("GET", body, StringComparison.Ordinal);
        Assert.Contains("/boom", body, StringComparison.Ordinal);
        Assert.Contains("visible-query", body, StringComparison.Ordinal);
        Assert.Contains("visible-header-value", body, StringComparison.Ordinal);
        Assert.Contains("GET /boom", body, StringComparison.Ordinal);
        Assert.Contains("boom-endpoint", body, StringComparison.Ordinal);
        Assert.Contains("req-dev-page-1", body, StringComparison.Ordinal);
        Assert.Contains("[redacted]", body, StringComparison.Ordinal);
        Assert.Contains("elsie-frame", body, StringComparison.Ordinal);
        Assert.Contains("prefers-color-scheme", body, StringComparison.Ordinal);
        Assert.DoesNotContain("secret-auth-value", body, StringComparison.Ordinal);
        Assert.DoesNotContain("secret-cookie-value", body, StringComparison.Ordinal);
        Assert.DoesNotContain("secret-api-key-value", body, StringComparison.Ordinal);
        Assert.DoesNotContain("secret-auth-token-value", body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Development_page_escapes_script_in_path_header_and_exception_message()
    {
        await using var server = await StartAsync(app => app.Module<DevModule>());
        var port = server.Endpoints[0].Port;
        const string injectedPath = "/files/<script>alert(1)</script>";
        using (var tcp = new TcpClient("127.0.0.1", port))
        {
            await using var stream = tcp.GetStream();
            var raw = Encoding.ASCII.GetBytes(
                $"GET {injectedPath} HTTP/1.1\r\nHost: localhost\r\nConnection: close\r\n\r\n");
            await stream.WriteAsync(raw);
            using var reader = new StreamReader(stream, Encoding.UTF8);
            var responseText = await reader.ReadToEndAsync();

            Assert.Contains("500", responseText, StringComparison.Ordinal);
            Assert.DoesNotContain("<script>alert(1)</script>", responseText, StringComparison.Ordinal);
            Assert.Contains("&lt;script&gt;alert(1)&lt;/script&gt;", responseText, StringComparison.Ordinal);
        }

        using var client = server.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/boom");
        request.Headers.TryAddWithoutValidation("X-Injected", "<script>alert('header')</script>");
        using var response = await client.SendAsync(request);
        var body = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain("<script>", body, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("&lt;script&gt;alert(&#39;header&#39;)&lt;/script&gt;", body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Development_page_shows_source_snippet_and_inner_exception_chain()
    {
        await using var server = await StartAsync(app => app.Module<DevModule>());
        using var client = server.CreateClient();

        using var sourceResponse = await client.GetAsync("/source");
        Assert.Equal(HttpStatusCode.InternalServerError, sourceResponse.StatusCode);
        var sourceBody = await sourceResponse.Content.ReadAsStringAsync();
        Assert.Contains("SOURCE_SNIPPET_MARKER", sourceBody, StringComparison.Ordinal);
        Assert.Contains("source-line highlighted", sourceBody, StringComparison.Ordinal);
        Assert.Contains("DevelopmentExperienceTests.cs", sourceBody, StringComparison.Ordinal);
        Assert.Contains("source-snippet-boom", sourceBody, StringComparison.Ordinal);

        using var innerResponse = await client.GetAsync("/inner");
        Assert.Equal(HttpStatusCode.InternalServerError, innerResponse.StatusCode);
        var innerBody = await innerResponse.Content.ReadAsStringAsync();
        Assert.Contains("outer-inner-marker", innerBody, StringComparison.Ordinal);
        Assert.Contains("middle-inner-marker", innerBody, StringComparison.Ordinal);
        Assert.Contains("deepest-inner-marker", innerBody, StringComparison.Ordinal);
        Assert.Contains("Inner exception", innerBody, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Production_never_renders_the_development_error_page()
    {
        await using (var server = await StartAsync(app => app.Module<DevModule>(), environment: "Production"))
        {
            using var client = server.CreateClient();
            using var response = await client.GetAsync("/boom");
            Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
            Assert.Contains("application/problem+json", response.Content.Headers.ContentType?.ToString() ?? string.Empty, StringComparison.OrdinalIgnoreCase);
            var body = await response.Content.ReadAsStringAsync();
            Assert.Contains("Internal Server Error", body, StringComparison.Ordinal);
            Assert.DoesNotContain("dev-page-boom-marker", body, StringComparison.Ordinal);
            Assert.DoesNotContain("InvalidOperationException", body, StringComparison.Ordinal);
            Assert.DoesNotContain("This page only appears in Development", body, StringComparison.Ordinal);
        }

        // Even an explicit legacy ShowExceptionDetails=true cannot leak details in Production.
        await using (var server = await StartAsync(
                         app => app.Configure(o => o.ShowExceptionDetails = true).Module<DevModule>(),
                         environment: "Production"))
        {
            using var client = server.CreateClient();
            using var response = await client.GetAsync("/boom");
            Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
            var body = await response.Content.ReadAsStringAsync();
            Assert.DoesNotContain("dev-page-boom-marker", body, StringComparison.Ordinal);
            Assert.Contains("application/problem+json", response.Content.Headers.ContentType?.ToString() ?? string.Empty, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public async Task Dev_error_page_can_be_disabled_with_AddElsieDevErrorPage()
    {
        await using var server = await StartAsync(
            app => app.Module<DevModule>(),
            services: s => s.AddElsieDevErrorPage(o => o.Enabled = false));
        using var client = server.CreateClient();
        using var response = await client.GetAsync("/boom");
        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.Contains("application/problem+json", response.Content.Headers.ContentType?.ToString() ?? string.Empty, StringComparison.OrdinalIgnoreCase);
        var body = await response.Content.ReadAsStringAsync();
        Assert.Contains("Internal Server Error", body, StringComparison.Ordinal);
        Assert.DoesNotContain("dev-page-boom-marker", body, StringComparison.Ordinal);
        Assert.DoesNotContain("This page only appears in Development", body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Dev_error_page_renders_for_early_failure_before_routing()
    {
        await using var server = await StartAsync(
            app => app.Module<DevModule>(),
            services: s => s.AddSingleton<IElsiePrincipalAttacher>(new ThrowingAttacher()));
        using var client = server.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/not-routed-yet");
        request.Headers.TryAddWithoutValidation("X-Request-Id", "early-request-id");
        using var response = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.Contains("text/html", response.Content.Headers.ContentType?.ToString() ?? string.Empty, StringComparison.OrdinalIgnoreCase);
        var body = await response.Content.ReadAsStringAsync();
        Assert.Contains("early-attacher-boom", body, StringComparison.Ordinal);
        Assert.Contains("early-request-id", body, StringComparison.Ordinal);
        Assert.Contains("no route matched", body, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("/not-routed-yet", body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Generic_host_AddElsieDevErrorPage_opt_out_is_honoured_in_development()
    {
        var urls = $"http://127.0.0.1:{GetFreePort()}";
        var builder = Host.CreateApplicationBuilder();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Elsie:Urls"] = urls,
            ["Logging:LogLevel:Default"] = "Warning"
        });
        builder.Services.AddElsieDevErrorPage(o => o.Enabled = false);
        builder.UseElsie(app =>
        {
            app.QuietConsole(false)
                .EnvironmentName("Development")
                .Configure(o => o.ScanEntryAssembly = false)
                .Module<DevModule>();
        });

        using var host = builder.Build();
        await host.StartAsync();
        try
        {
            using var client = new HttpClient { BaseAddress = new Uri(urls + "/") };
            using var response = await client.GetAsync("/boom");
            Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
            var body = await response.Content.ReadAsStringAsync();
            Assert.DoesNotContain("dev-page-boom-marker", body, StringComparison.Ordinal);
            Assert.Contains("application/problem+json", response.Content.Headers.ContentType?.ToString() ?? string.Empty, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            await host.StopAsync(cts.Token);
        }
    }

    [Fact]
    public async Task Production_renders_generic_500_for_early_attacher_failure()
    {
        await using var server = await StartAsync(
            app => app.Module<DevModule>(),
            services: s => s.AddSingleton<IElsiePrincipalAttacher>(new ThrowingAttacher()),
            environment: "Production");
        using var client = server.CreateClient();
        using var response = await client.GetAsync("/boom");

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.Contains("application/problem+json", response.Content.Headers.ContentType?.ToString() ?? string.Empty, StringComparison.OrdinalIgnoreCase);
        var body = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain("early-attacher-boom", body, StringComparison.Ordinal);
        Assert.DoesNotContain("InvalidOperationException", body, StringComparison.Ordinal);
        Assert.DoesNotContain(" at Elsie", body, StringComparison.Ordinal);
    }

    private static int GetFreePort()
    {
        var l = new TcpListener(IPAddress.Loopback, 0);
        l.Start();
        var port = ((IPEndPoint)l.LocalEndpoint).Port;
        l.Stop();
        return port;
    }
}
