using System.Diagnostics.Metrics;
using System.Globalization;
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

/// <summary>Prometheus metrics endpoint for the Elsie host.</summary>
public static class ElsieMetricsAppExtensions
{
    /// <summary>
    /// Serve Prometheus text metrics at <paramref name="path"/> (default <c>/metrics</c>) from the
    /// built-in <c>Elsie</c> meter: request counts/durations, active requests/connections, body bytes
    /// and WebSocket connections.
    /// </summary>
    public static ElsieApp Metrics(this ElsieApp app, string path = "/metrics")
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var collector = new ElsieMetricsCollector();
        app.Get(path, () => ElsieResult.Text(
            collector.Scrape(),
            contentType: "text/plain; version=0.0.4; charset=utf-8"));
        return app;
    }
}
