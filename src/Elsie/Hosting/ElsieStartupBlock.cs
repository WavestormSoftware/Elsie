using System.Reflection;
using System.Text;
using Elsie.Routing;
using Microsoft.Extensions.Logging;

namespace Elsie.Web.Hosting;

internal sealed record ElsieStartupLine(LogLevel Level, string Text);

internal static class ElsieStartupBlock
{
    internal static IReadOnlyList<ElsieStartupLine> Build(
        ElsieStartupOptions options,
        string environmentName,
        IReadOnlyList<string> listeningUrls,
        IReadOnlyList<RouteDescriptor> routes,
        double startupElapsedMs,
        bool plainHttp,
        string? applicationName = null,
        string? applicationVersion = null)
    {
        var lines = new List<ElsieStartupLine>();
        var (name, version) = GetApplicationIdentity();
        name = applicationName ?? name;
        version = applicationVersion ?? version;

        // 1. One-line banner with app name and version.
        lines.Add(new ElsieStartupLine(LogLevel.Information, $"{name} {version}"));

        // 2. Environment.
        lines.Add(new ElsieStartupLine(LogLevel.Information, $"Environment: {environmentName}"));

        // 3. Listening URLs.
        if (listeningUrls.Count == 0)
        {
            lines.Add(new ElsieStartupLine(LogLevel.Information, "Listening on (none)"));
        }
        else
        {
            foreach (var url in listeningUrls)
            {
                lines.Add(new ElsieStartupLine(LogLevel.Information, $"Listening on {url}"));
            }
        }

        if (plainHttp && string.Equals(environmentName, "Production", StringComparison.OrdinalIgnoreCase))
        {
            lines.Add(new ElsieStartupLine(
                LogLevel.Warning,
                "Warning: serving plain HTTP in Production. Configure HTTPS before exposing this app."));
        }

        // 4. Route table summary (or full table when verbose).
        var counts = routes
            .GroupBy(static r => r.Method, StringComparer.OrdinalIgnoreCase)
            .OrderBy(static g => MethodOrder(g.Key))
            .ThenBy(static g => g.Key, StringComparer.OrdinalIgnoreCase)
            .Select(static g => $"{g.Key.ToUpperInvariant()} {g.Count()}")
            .ToArray();
        var summary = routes.Count == 0
            ? "Routes: 0"
            : $"Routes: {routes.Count} ({string.Join(", ", counts)})";
        lines.Add(new ElsieStartupLine(LogLevel.Information, summary));

        if (routes.Count == 0)
        {
            lines.Add(new ElsieStartupLine(LogLevel.Warning, "Warning: no routes are registered."));
        }

        if (options.VerboseRoutes && routes.Count > 0)
        {
            var methodWidth = Math.Max(6, routes.Max(static r => r.Method.Length));
            var templateWidth = Math.Max(8, routes.Max(static r => r.Template.Length));
            foreach (var route in routes
                         .OrderBy(static r => r.Template, StringComparer.OrdinalIgnoreCase)
                         .ThenBy(static r => r.Method, StringComparer.OrdinalIgnoreCase))
            {
                var handler = route.HandlerName ?? route.Handler.Method.Name;
                lines.Add(new ElsieStartupLine(
                    LogLevel.Information,
                    $"  {route.Method.PadRight(methodWidth)}  {route.Template.PadRight(templateWidth)}  {handler}"));
            }
        }

        // 5. Ready line with startup time.
        lines.Add(new ElsieStartupLine(
            LogLevel.Information,
            $"Ready in {Math.Max(0, startupElapsedMs).ToString("0", System.Globalization.CultureInfo.InvariantCulture)} ms"));

        return lines;
    }

    private static int MethodOrder(string method) => method.ToUpperInvariant() switch
    {
        "GET" => 0,
        "POST" => 1,
        "PUT" => 2,
        "PATCH" => 3,
        "DELETE" => 4,
        "HEAD" => 5,
        "OPTIONS" => 6,
        _ => 10
    };

    internal static (string Name, string Version) GetApplicationIdentity()
    {
        var assembly = Assembly.GetEntryAssembly() ?? Assembly.GetExecutingAssembly();
        var name = assembly.GetName().Name ?? "Elsie";
        var version = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
            ?? assembly.GetName().Version?.ToString()
            ?? "1.0.0";
        var plus = version.IndexOf('+');
        if (plus > 0)
        {
            version = version[..plus];
        }

        return (name, version);
    }
}

/// <summary>
/// Console sink for startup, warnings and request completion lines. Respects the configured
/// log level, and only emits ANSI status colors for a real interactive terminal.
/// </summary>
internal sealed class ElsieConsoleOutput
{
    private readonly Func<TextWriter> _writer;
    private readonly bool? _color;
    private readonly object _gate = new();
    private readonly LogLevel _minimumLevel;

    public ElsieConsoleOutput(
        TextWriter? writer = null,
        bool? color = null,
        LogLevel minimumLevel = LogLevel.Information)
    {
        _writer = writer is null ? static () => Console.Out : () => writer;
        _color = color;
        _minimumLevel = minimumLevel;
    }

    public bool IsEnabled(LogLevel level) =>
        level != LogLevel.None
        && _minimumLevel != LogLevel.None
        && level >= _minimumLevel;

    public void WriteLine(string text)
    {
        lock (_gate)
        {
            var writer = _writer();
            writer.WriteLine(text);
            writer.Flush();
        }
    }

    public void WriteStartupLine(ElsieStartupLine line)
    {
        if (!IsEnabled(line.Level))
        {
            return;
        }

        WriteLine(line.Text);
    }

    public void WriteRequestLine(string method, string path, int statusCode, double durationMs, LogLevel level)
    {
        if (!IsEnabled(level))
        {
            return;
        }

        WriteLine(FormatRequestLine(method, path, statusCode, durationMs, UseColor));
    }

    internal static string FormatRequestLine(
        string method,
        string path,
        int statusCode,
        double durationMs,
        bool color)
    {
        var status = statusCode.ToString(System.Globalization.CultureInfo.InvariantCulture).PadLeft(3);
        var coloredStatus = color ? ColorizeStatus(status, statusCode) : status;
        return $"{method.ToUpperInvariant().PadRight(7)} {path.PadRight(36)} {coloredStatus} {durationMs.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture),8} ms";
    }

    internal static string ColorizeStatus(string status, int statusCode)
    {
        var color = statusCode switch
        {
            >= 200 and < 300 => "32", // green
            >= 300 and < 400 => "36", // cyan
            >= 400 and < 500 => "33", // yellow
            >= 500 and < 600 => "31", // red
            _ => null
        };
        return color is null ? status : $"\x1b[{color}m{status}\x1b[0m";
    }

    private bool UseColor => _color ?? (!Console.IsOutputRedirected
        && string.IsNullOrEmpty(Environment.GetEnvironmentVariable("NO_COLOR")));

    internal static LogLevel ResolveMinimumLevel(
        Microsoft.Extensions.Configuration.IConfiguration? configuration,
        ILoggerFactory? loggerFactory,
        string category,
        LogLevel fallback = LogLevel.Information)
    {
        var configured = ResolveConfiguredLevel(configuration, category, fallback);
        if (loggerFactory is not null)
        {
            var logger = loggerFactory.CreateLogger(category);
            var loggerMinimum = DetectLoggerMinimum(logger);
            if (loggerMinimum > configured)
            {
                configured = loggerMinimum;
            }
        }

        return configured;
    }

    private static LogLevel ResolveConfiguredLevel(
        Microsoft.Extensions.Configuration.IConfiguration? configuration,
        string category,
        LogLevel fallback)
    {
        if (configuration is null)
        {
            return fallback;
        }

        var section = configuration.GetSection("Logging:LogLevel");
        var raw = section[category]
            ?? section["Elsie"]
            ?? section["Default"]
            ?? configuration["Elsie:LogLevel"];
        if (!string.IsNullOrWhiteSpace(raw)
            && Enum.TryParse<LogLevel>(raw, ignoreCase: true, out var parsed))
        {
            return parsed;
        }

        return fallback;
    }

    private static LogLevel DetectLoggerMinimum(ILogger logger)
    {
        foreach (var level in new[]
                 {
                     LogLevel.Trace, LogLevel.Debug, LogLevel.Information,
                     LogLevel.Warning, LogLevel.Error, LogLevel.Critical
                 })
        {
            if (logger.IsEnabled(level))
            {
                return level;
            }
        }

        return LogLevel.None;
    }
}
