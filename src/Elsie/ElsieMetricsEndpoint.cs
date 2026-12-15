using System.Diagnostics.Metrics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Elsie.Web.Hosting;

namespace Elsie.Web;

/// <summary>
/// Collects <see cref="ElsieMetrics"/> instruments through a <see cref="MeterListener"/> and renders
/// them in Prometheus text exposition format (version 0.0.4).
/// </summary>
internal sealed class ElsieMetricsCollector : IDisposable
{
    private readonly MeterListener _listener = new();
    private readonly object _gate = new();
    private readonly Dictionary<string, Metric> _metrics = new(StringComparer.Ordinal);

    public ElsieMetricsCollector()
    {
        _listener.InstrumentPublished = (instrument, listener) =>
        {
            if (ReferenceEquals(instrument.Meter, ElsieMetrics.Meter))
            {
                listener.EnableMeasurementEvents(instrument);
            }
        };
        _listener.SetMeasurementEventCallback<long>((instrument, value, tags, _) => Record(instrument, value, tags));
        _listener.SetMeasurementEventCallback<double>((instrument, value, tags, _) => Record(instrument, value, tags));
        _listener.Start();
    }

    public string Scrape()
    {
        lock (_gate)
        {
            var sb = new StringBuilder();
            foreach (var group in _metrics.Values.GroupBy(static m => m.Name, StringComparer.Ordinal).OrderBy(static g => g.Key, StringComparer.Ordinal))
            {
                var first = group.First();
                var name = SanitizeName(group.Key);
                sb.Append("# TYPE ").Append(name).Append(' ').Append(first.Type).Append('\n');
                foreach (var metric in group.OrderBy(static m => m.Tags, StringComparer.Ordinal))
                {
                    if (metric.Type == "histogram")
                    {
                        sb.Append(name).Append("_bucket").Append(TagSet(metric.Tags, "le", "+Inf")).Append(' ')
                            .Append(metric.Count.ToString(CultureInfo.InvariantCulture)).Append('\n');
                        sb.Append(name).Append("_count").Append(TagSet(metric.Tags)).Append(' ')
                            .Append(metric.Count.ToString(CultureInfo.InvariantCulture)).Append('\n');
                        sb.Append(name).Append("_sum").Append(TagSet(metric.Tags)).Append(' ')
                            .Append(metric.Sum.ToString("R", CultureInfo.InvariantCulture)).Append('\n');
                    }
                    else
                    {
                        sb.Append(name).Append(TagSet(metric.Tags)).Append(' ')
                            .Append(metric.Value.ToString("R", CultureInfo.InvariantCulture)).Append('\n');
                    }
                }
            }

            return sb.ToString();
        }
    }

    public void Dispose() => _listener.Dispose();

    private void Record<T>(Instrument instrument, T value, ReadOnlySpan<KeyValuePair<string, object?>> tags)
        where T : struct
    {
        var tagText = BuildTags(tags);
        var key = instrument.Name + "\n" + tagText;
        var numeric = Convert.ToDouble(value, CultureInfo.InvariantCulture);
        lock (_gate)
        {
            if (!_metrics.TryGetValue(key, out var metric))
            {
                metric = new Metric
                {
                    Name = instrument.Name,
                    Type = instrument is Histogram<double> ? "histogram" : instrument is UpDownCounter<long> ? "gauge" : "counter",
                    Tags = tagText
                };
                _metrics[key] = metric;
            }

            if (metric.Type == "histogram")
            {
                metric.Count++;
                metric.Sum += numeric;
            }
            else
            {
                metric.Value += numeric;
            }
        }
    }

    private static string BuildTags(ReadOnlySpan<KeyValuePair<string, object?>> tags)
    {
        if (tags.Length == 0)
        {
            return string.Empty;
        }

        var sb = new StringBuilder();
        var first = true;
        foreach (var (key, value) in tags)
        {
            if (!first)
            {
                sb.Append(',');
            }

            first = false;
            sb.Append(key).Append("=\"").Append(Escape(Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty)).Append('"');
        }

        return sb.ToString();
    }

    private static string TagSet(string tags, string? extraKey = null, string? extraValue = null)
    {
        if (string.IsNullOrEmpty(tags) && extraKey is null)
        {
            return string.Empty;
        }

        var sb = new StringBuilder("{");
        sb.Append(tags);
        if (extraKey is not null)
        {
            if (tags.Length > 0)
            {
                sb.Append(',');
            }

            sb.Append(extraKey).Append("=\"").Append(Escape(extraValue ?? string.Empty)).Append('"');
        }

        return sb.Append('}').ToString();
    }

    private static string Escape(string value) =>
        value.Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("\"", "\\\"", StringComparison.Ordinal)
            .Replace("\n", "\\n", StringComparison.Ordinal);

    private static string SanitizeName(string name)
    {
        var sb = new StringBuilder(name.Length);
        foreach (var c in name)
        {
            sb.Append(char.IsAsciiLetterOrDigit(c) || c == '_' ? c : '_');
        }

        if (sb.Length == 0 || char.IsAsciiDigit(sb[0]))
        {
            sb.Insert(0, '_');
        }

        return sb.ToString();
    }

    private sealed class Metric
    {
        public required string Name { get; init; }
        public required string Type { get; init; }
        public required string Tags { get; init; }
        public double Value { get; set; }
        public long Count { get; set; }
        public double Sum { get; set; }
    }
}

/// <summary>Access-control options for the built-in Prometheus metrics endpoint.</summary>
public sealed class ElsieMetricsEndpointOptions
{
    /// <summary>
    /// Require <c>Authorization: Bearer &lt;token&gt;</c> (or <see cref="HeaderName"/>) with this
    /// constant-time-compared token. Missing or wrong credentials return 401 with
    /// <c>WWW-Authenticate: Bearer</c>.
    /// </summary>
    public string? BearerToken { get; set; }

    /// <summary>
    /// Allow-list predicate (for example check <c>ctx.Request.RemoteIp</c> or an internal
    /// header). A false result returns 404 so the endpoint stays hidden.
    /// </summary>
    public Func<ElsieContext, bool>? AllowPredicate { get; set; }

    /// <summary>
    /// Explicitly allow unauthenticated access in non-Development environments. Default false,
    /// so <c>/metrics</c> returns 404 in Production unless a bearer token, predicate or this
    /// opt-in is configured. Development remains open by default.
    /// </summary>
    public bool AllowAnonymous { get; set; }

    /// <summary>Header inspected for the bearer token. Default <c>Authorization</c>.</summary>
    public string HeaderName { get; set; } = "Authorization";
}

/// <summary>Prometheus metrics endpoint for the Elsie host.</summary>
public static class ElsieMetricsAppExtensions
{
    /// <summary>
    /// Serve Prometheus text metrics at <paramref name="path"/> (default <c>/metrics</c>) from the
    /// built-in <c>Elsie</c> meter: request counts/durations, active requests/connections, body bytes
    /// and WebSocket connections. In Production the endpoint returns 404 unless a guard
    /// (<see cref="ElsieMetricsEndpointOptions.BearerToken"/>,
    /// <see cref="ElsieMetricsEndpointOptions.AllowPredicate"/> or
    /// <see cref="ElsieMetricsEndpointOptions.AllowAnonymous"/>) is configured.
    /// </summary>
    public static ElsieApp Metrics(this ElsieApp app, string path = "/metrics") =>
        app.Metrics(path, static _ => { });

    /// <summary>
    /// Serve Prometheus text metrics with explicit access controls (bearer token, allow-list
    /// predicate, or explicit anonymous opt-in in Production).
    /// </summary>
    public static ElsieApp Metrics(this ElsieApp app, string path, Action<ElsieMetricsEndpointOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(configure);

        var options = new ElsieMetricsEndpointOptions();
        configure(options);
        var collector = new ElsieMetricsCollector();
        app.Get(path, (ElsieContext ctx) =>
        {
            var denied = AuthorizeMetrics(app, options, ctx);
            return denied ?? ElsieResult.Text(
                collector.Scrape(),
                contentType: "text/plain; version=0.0.4; charset=utf-8");
        });
        return app;
    }

    private static ElsieResult? AuthorizeMetrics(ElsieApp app, ElsieMetricsEndpointOptions options, ElsieContext ctx)
    {
        if (options.BearerToken is { } token)
        {
            var headerName = string.IsNullOrWhiteSpace(options.HeaderName) ? "Authorization" : options.HeaderName;
            var header = ctx.Request.GetHeader(headerName);
            if (string.IsNullOrEmpty(header)
                || !header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
            {
                return Unauthorized();
            }

            var supplied = header["Bearer ".Length..].Trim();
            if (!FixedTimeEquals(supplied, token))
            {
                return Unauthorized();
            }
        }

        if (options.AllowPredicate is { } predicate && !predicate(ctx))
        {
            return ElsieResult.Problem(404, "Not Found", "Metrics endpoint is not available.");
        }

        if (options.BearerToken is null && options.AllowPredicate is null && !options.AllowAnonymous
            && !string.Equals(app.ResolvedEnvironmentName, "Development", StringComparison.OrdinalIgnoreCase))
        {
            return ElsieResult.Problem(404, "Not Found", "Metrics endpoint is disabled unless a guard is configured.");
        }

        return null;
    }

    private static ElsieResult Unauthorized() =>
        ElsieResult.Problem(401, "Unauthorized", "A valid bearer token is required.")
            .WithHeader("WWW-Authenticate", "Bearer");

    private static bool FixedTimeEquals(string supplied, string expected)
    {
        var a = Encoding.UTF8.GetBytes(supplied);
        var b = Encoding.UTF8.GetBytes(expected);
        return a.Length == b.Length && CryptographicOperations.FixedTimeEquals(a, b);
    }
}
