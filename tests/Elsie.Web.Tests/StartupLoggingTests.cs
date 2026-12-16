using System.Net;
using System.Net.Sockets;
using Elsie.Web.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Xunit;

namespace Elsie.Web.Tests;

public class StartupLoggingTests
{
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

    private sealed class StartupModule : ElsieModule
    {
        public StartupModule()
        {
            Get("/ping", () => ElsieResult.Text("pong"));
            Get("/boom", _ => throw new InvalidOperationException("startup-boom-marker"));
            Post("/submit", () => ElsieResult.Text("ok"));
        }
    }

    private sealed class NoRoutesModule : ElsieModule
    {
    }

    private static ILoggerFactory CreateLoggerFactory(CapturingLoggerProvider provider) =>
        LoggerFactory.Create(b =>
        {
            b.SetMinimumLevel(LogLevel.Trace);
            b.AddProvider(provider);
        });

    private static List<string> StartupLines(CapturingLoggerProvider provider) =>
        provider.Entries
            .Where(static e => e.Category == "Elsie.Startup")
            .Select(static e => e.Message)
            .ToList();

    [Fact]
    public async Task Startup_block_has_banner_environment_urls_routes_and_ready_in_order()
    {
        var provider = new CapturingLoggerProvider();
        using var factory = CreateLoggerFactory(provider);
        await using var server = await ElsieApp.Create()
            .QuietConsole(false)
            .Listen(IPAddress.Loopback, 0)
            .EnvironmentName("Development")
            .Logging(factory)
            .Configure(o => o.ScanEntryAssembly = false)
            .Module<StartupModule>()
            .StartAsync();

        var lines = StartupLines(provider);
        Assert.True(lines.Count >= 5, $"Expected startup block lines, got: {string.Join(" | ", lines)}");

        var identity = ElsieStartupBlock.GetApplicationIdentity();
        Assert.Contains(identity.Name, lines[0], StringComparison.Ordinal);
        Assert.Contains(identity.Version, lines[0], StringComparison.Ordinal);
        Assert.StartsWith("Environment: Development", lines[1], StringComparison.Ordinal);
        Assert.StartsWith("Listening on http://127.0.0.1:", lines[2], StringComparison.Ordinal);
        Assert.Contains(server.Endpoints[0].Port.ToString(System.Globalization.CultureInfo.InvariantCulture), lines[2], StringComparison.Ordinal);
        Assert.Contains("Routes: 3", lines[3], StringComparison.Ordinal);
        Assert.Contains("GET 2", lines[3], StringComparison.Ordinal);
        Assert.Contains("POST 1", lines[3], StringComparison.Ordinal);

        var ready = lines[^1];
        Assert.StartsWith("Ready in ", ready, StringComparison.Ordinal);
        Assert.EndsWith(" ms", ready, StringComparison.Ordinal);
        Assert.DoesNotContain(lines, static l => l.Contains("Now listening", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Startup_block_prints_full_route_table_when_verbose_config_is_on()
    {
        var provider = new CapturingLoggerProvider();
        using var factory = CreateLoggerFactory(provider);
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Elsie:Server:Startup:VerboseRoutes"] = "true"
            })
            .Build();

        await using var server = await ElsieApp.Create()
            .QuietConsole(false)
            .Listen(IPAddress.Loopback, 0)
            .EnvironmentName("Development")
            .Logging(factory)
            .Configure(config)
            .Configure(o => o.ScanEntryAssembly = false)
            .Module<StartupModule>()
            .StartAsync();

        var lines = StartupLines(provider);
        Assert.Contains(lines, static l => l.Contains("Routes: 3", StringComparison.Ordinal));
        Assert.Contains(lines, static l => l.TrimStart().StartsWith("GET", StringComparison.Ordinal)
            && l.Contains("/ping", StringComparison.Ordinal));
        Assert.Contains(lines, static l => l.TrimStart().StartsWith("GET", StringComparison.Ordinal)
            && l.Contains("/boom", StringComparison.Ordinal));
        Assert.Contains(lines, static l => l.TrimStart().StartsWith("POST", StringComparison.Ordinal)
            && l.Contains("/submit", StringComparison.Ordinal));
        Assert.StartsWith("Ready in ", lines[^1], StringComparison.Ordinal);
    }

    [Fact]
    public async Task Startup_block_can_be_disabled()
    {
        var provider = new CapturingLoggerProvider();
        using var factory = CreateLoggerFactory(provider);
        await using var server = await ElsieApp.Create()
            .QuietConsole(false)
            .Listen(IPAddress.Loopback, 0)
            .EnvironmentName("Development")
            .Logging(factory)
            .Startup(o => o.Enabled = false)
            .Configure(o => o.ScanEntryAssembly = false)
            .Module<StartupModule>()
            .StartAsync();

        Assert.Empty(StartupLines(provider));
    }

    [Fact]
    public async Task Startup_block_respects_loglevel_configuration()
    {
        var provider = new CapturingLoggerProvider();
        using var factory = CreateLoggerFactory(provider);
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Logging:LogLevel:Default"] = "Warning"
            })
            .Build();

        await using var server = await ElsieApp.Create()
            .QuietConsole(false)
            .Listen(IPAddress.Loopback, 0)
            .EnvironmentName("Development")
            .Logging(factory)
            .Configure(config)
            .Configure(o => o.ScanEntryAssembly = false)
            .Module<StartupModule>()
            .StartAsync();

        Assert.Empty(StartupLines(provider));
    }

    [Fact]
    public async Task Production_plain_http_and_no_routes_warnings_are_printed()
    {
        var provider = new CapturingLoggerProvider();
        using var factory = CreateLoggerFactory(provider);
        await using var server = await ElsieApp.Create()
            .QuietConsole(false)
            .Listen(IPAddress.Loopback, 0)
            .EnvironmentName("Production")
            .Logging(factory)
            .Configure(o => o.ScanEntryAssembly = false)
            .Module<NoRoutesModule>()
            .StartAsync();

        var lines = StartupLines(provider);
        Assert.Contains(lines, static l => l.Contains("Warning: serving plain HTTP in Production", StringComparison.Ordinal));
        Assert.Contains(lines, static l => l.Contains("Warning: no routes are registered.", StringComparison.Ordinal));
        Assert.Contains(lines, static l => l.Contains("Routes: 0", StringComparison.Ordinal));
        Assert.Contains(lines, static l => l.Contains("Environment: Production", StringComparison.Ordinal));
    }

    [Fact]
    public async Task One_completion_line_per_request_and_error_request_does_not_print_twice()
    {
        var provider = new CapturingLoggerProvider();
        using var factory = CreateLoggerFactory(provider);
        await using var server = await ElsieApp.Create()
            .QuietConsole(false)
            .Listen(IPAddress.Loopback, 0)
            .EnvironmentName("Development")
            .Logging(factory)
            .Configure(o => o.ScanEntryAssembly = false)
            .Module<StartupModule>()
            .StartAsync();

        using var client = server.CreateClient();
        using (var ok = await client.GetAsync("/ping"))
        {
            Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        }

        using (var boom = await client.GetAsync("/boom"))
        {
            Assert.Equal(HttpStatusCode.InternalServerError, boom.StatusCode);
        }

        var requestLines = provider.Entries
            .Where(static e => e.Category == "Elsie.Request" && e.Message.StartsWith("HTTP ", StringComparison.Ordinal))
            .Select(static e => e.Message)
            .ToList();

        Assert.Equal(2, requestLines.Count);
        Assert.Single(requestLines, l => l.Contains("/ping", StringComparison.Ordinal) && l.Contains("200", StringComparison.Ordinal));
        Assert.Single(requestLines, l => l.Contains("/boom", StringComparison.Ordinal) && l.Contains("500", StringComparison.Ordinal));
        Assert.DoesNotContain(provider.Entries, static e => e.Message.Contains("unhandled exception", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Console_output_is_quiet_below_configured_level()
    {
        using var writer = new StringWriter();
        var output = new ElsieConsoleOutput(writer, color: false, minimumLevel: LogLevel.Warning);
        output.WriteStartupLine(new ElsieStartupLine(LogLevel.Information, "info line"));
        output.WriteStartupLine(new ElsieStartupLine(LogLevel.Warning, "warning line"));
        output.WriteRequestLine("GET", "/ping", 200, 1.0, LogLevel.Information);

        var text = writer.ToString();
        Assert.DoesNotContain("info line", text, StringComparison.Ordinal);
        Assert.DoesNotContain("/ping", text, StringComparison.Ordinal);
        Assert.Contains("warning line", text, StringComparison.Ordinal);

        using var quietWriter = new StringWriter();
        var quiet = new ElsieConsoleOutput(quietWriter, color: false, minimumLevel: LogLevel.None);
        quiet.WriteStartupLine(new ElsieStartupLine(LogLevel.Warning, "warning line"));
        Assert.Equal(string.Empty, quietWriter.ToString());
    }

    [Fact]
    public void Console_request_line_aligns_columns_and_colors_status_by_class()
    {
        var ok = ElsieConsoleOutput.FormatRequestLine("GET", "/a", 200, 1.25, color: true);
        var redirect = ElsieConsoleOutput.FormatRequestLine("GET", "/a", 302, 2.5, color: true);
        var clientError = ElsieConsoleOutput.FormatRequestLine("GET", "/a", 404, 3.0, color: true);
        var serverError = ElsieConsoleOutput.FormatRequestLine("GET", "/longer-path", 500, 4.0, color: true);

        Assert.Contains("\x1b[32m200\x1b[0m", ok, StringComparison.Ordinal);
        Assert.Contains("\x1b[36m302\x1b[0m", redirect, StringComparison.Ordinal);
        Assert.Contains("\x1b[33m404\x1b[0m", clientError, StringComparison.Ordinal);
        Assert.Contains("\x1b[31m500\x1b[0m", serverError, StringComparison.Ordinal);
        Assert.Equal(ok.IndexOf("\x1b[32m", StringComparison.Ordinal), clientError.IndexOf("\x1b[33m", StringComparison.Ordinal));
        Assert.Contains("1.3 ms", ok, StringComparison.Ordinal);

        var plain = ElsieConsoleOutput.FormatRequestLine("GET", "/a", 200, 1.25, color: false);
        Assert.DoesNotContain("\x1b[", plain, StringComparison.Ordinal);
        Assert.Contains("GET", plain, StringComparison.Ordinal);
        Assert.Contains("/a", plain, StringComparison.Ordinal);
        Assert.Contains("200", plain, StringComparison.Ordinal);
        Assert.Contains("1.3 ms", plain, StringComparison.Ordinal);
    }
}
