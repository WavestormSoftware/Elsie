using Microsoft.Extensions.Logging;

namespace Elsie.Web;

/// <summary>Structured access-log configuration for the Elsie host.</summary>
public sealed class ElsieRequestLogOptions
{
    /// <summary>Emit one completion log line per request. Default true (also requires <see cref="ElsieServerOptions.LogRequests"/>).</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>
    /// Minimum level of completion lines to emit. Normal requests log at
    /// <see cref="LogLevel.Information"/> and slow requests at <see cref="LogLevel.Warning"/>.
    /// Default <see cref="LogLevel.Information"/>; set <see cref="LogLevel.Warning"/> to log only
    /// slow requests, or <see cref="LogLevel.None"/> to disable completion lines.
    /// </summary>
    public LogLevel MinimumLevel { get; set; } = LogLevel.Information;

    /// <summary>
    /// Requests at or above this duration log at <see cref="LogLevel.Warning"/> instead of
    /// <see cref="MinimumLevel"/>. Default one second; null or zero disables the slow warning.
    /// </summary>
    public TimeSpan? SlowRequestWarningThreshold { get; set; } = TimeSpan.FromSeconds(1);

    /// <summary>
    /// Include the raw query string in the completion line. Default false; query strings often
    /// carry tokens or personal data.
    /// </summary>
    public bool IncludeQueryString { get; set; }

    /// <summary>
    /// Include request header names/values in the completion line. Default false. Sensitive
    /// headers (Authorization, Cookie, API key and similar) are always redacted.
    /// </summary>
    public bool IncludeHeaders { get; set; }
}

/// <summary>Request-id header behavior for the Elsie host.</summary>
public sealed class ElsieRequestIdOptions
{
    private const string DefaultHeaderName = "X-Request-Id";
    private string _headerName = DefaultHeaderName;

    /// <summary>
    /// When true (default), the host generates or accepts a safe request id and echoes it on
    /// <see cref="HeaderName"/>. Set false to omit the request-id response header and skip
    /// request-id generation.
    /// </summary>
    public bool Enabled { get; set; } = true;

    /// <summary>
    /// Response header that echoes the request id, and the primary incoming header when
    /// <see cref="AcceptIncomingHeader"/> is true. Default <c>X-Request-Id</c>.
    /// </summary>
    public string HeaderName
    {
        get => _headerName;
        set
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(value);
            foreach (var c in value)
            {
                if (!char.IsAsciiLetterOrDigit(c) && c is not '-' and not '_' and not '.')
                {
                    throw new ArgumentException("Request id header name contains invalid characters.", nameof(value));
                }
            }

            _headerName = value;
        }
    }

    /// <summary>
    /// Accept a safe incoming id from <see cref="HeaderName"/>; generate a new id when false.
    /// Invalid incoming values always generate a new id. Default true.
    /// </summary>
    public bool AcceptIncomingHeader { get; set; } = true;

    /// <summary>
    /// Also accept <c>X-Correlation-Id</c> when <see cref="HeaderName"/> has no value. Default
    /// true to match the original host behavior.
    /// </summary>
    public bool AcceptCorrelationIdHeader { get; set; } = true;

    /// <summary>
    /// When a W3C <c>traceparent</c> parent is present and a server Activity is created, align the
    /// request id with the trace id (original behavior). Default true.
    /// </summary>
    public bool AlignWithTraceIdWhenParented { get; set; } = true;
}
