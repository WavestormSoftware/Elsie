using System.Collections;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using Elsie.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Elsie.Web.Hosting;

/// <summary>OpenAPI + static + filters + dispatcher — shared by HTTP/1.1 and HTTP/2.</summary>
internal sealed class HostDispatch
{
    private static readonly ActivitySource ActivitySource = new("Elsie");

    private readonly IServiceProvider _services;
    private readonly ElsieDispatcher _dispatcher;
    private readonly ElsieServerFeatures _features;
    private readonly ElsieServerOptions _serverOptions;
    private readonly IElsiePrincipalAttacher[] _attachers;
    private readonly ILogger _logger;
    private readonly ElsieOptions? _appOptions;
    private readonly ElsieConsoleOutput? _console;
    private readonly LogLevel _configuredMinimumLevel;

    public HostDispatch(
        IServiceProvider services,
        ElsieDispatcher dispatcher,
        ElsieServerFeatures features,
        ElsieServerOptions? serverOptions = null,
        ILoggerFactory? loggerFactory = null,
        ElsieConsoleOutput? console = null)
    {
        _services = services;
        _dispatcher = dispatcher;
        _features = features;
        _serverOptions = serverOptions ?? new ElsieServerOptions();
        _attachers = services.GetServices<IElsiePrincipalAttacher>().ToArray();
        _appOptions = services.GetService<ElsieOptions>();
        _console = console;
        var configuration = services.GetService<Microsoft.Extensions.Configuration.IConfiguration>();
        _configuredMinimumLevel = ElsieConsoleOutput.ResolveMinimumLevel(
            configuration,
            loggerFactory: null,
            "Elsie.Request",
            fallback: LogLevel.Trace);
        var factory = loggerFactory ?? services.GetService<ILoggerFactory>() ?? NullLoggerFactory.Instance;
        _logger = factory.CreateLogger("Elsie.Request");
    }

    public async Task<ElsieHttpResponse> ProcessAsync(
        ElsieRequest request,
        CancellationToken cancellationToken)
    {
        var routeTemplate = ResolveRouteTemplate(request);
        request.RouteTemplate = routeTemplate;
        var routeTag = routeTemplate ?? "(unmatched)";

        EnsureTraceIdentifier(request);

        ActivityContext parentContext = default;
        var hasParent = false;
        var traceparent = request.GetHeader("traceparent");
        if (!string.IsNullOrWhiteSpace(traceparent))
        {
            var tracestate = request.GetHeader("tracestate");
            hasParent = ActivityContext.TryParse(traceparent, tracestate, out parentContext);
        }

        var spanName = $"{request.Method} {routeTag}";
        using var activity = hasParent
            ? ActivitySource.StartActivity(spanName, ActivityKind.Server, parentContext)
            : ActivitySource.StartActivity(spanName, ActivityKind.Server);

        if (activity is not null)
        {
            activity.SetTag("http.method", request.Method);
            activity.SetTag("http.request.method", request.Method);
            activity.SetTag("http.route", routeTag);
            activity.SetTag("elsie.trace_id", activity.TraceId.ToString());
            // Align request id with W3C when activity is parented/created.
            if (_serverOptions.RequestId.AlignWithTraceIdWhenParented
                && (hasParent || string.IsNullOrWhiteSpace(request.TraceIdentifier)))
            {
                request.TraceIdentifier = activity.TraceId.ToString();
            }
        }

        var traceId = activity?.TraceId.ToString()
            ?? (hasParent ? parentContext.TraceId.ToString() : null)
            ?? string.Empty;

        using var logScope = _logger.BeginScope(new RequestLogScope(
            request.TraceIdentifier ?? string.Empty,
            request.Method,
            routeTag,
            traceId));

        var start = Stopwatch.GetTimestamp();
        ElsieMetrics.ActiveRequests.Add(1);
        if (request.ContentLength is > 0)
        {
            ElsieMetrics.RequestBytesRead.Add(request.ContentLength.Value);
        }

        ElsieHttpResponse response;
        try
        {
            response = await ProcessCoreAsync(request, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            // Response-header CR/LF injection rejected at bake time (FromDispatch merge) is a
            // client error — surface 400, never 500. The injection stays blocked by ElsieHeaders.
            if (ex is ElsieHeaderValidationException headerValidation)
            {
                RecordException(activity, ex);
                response = FromResult(ElsieResult.Problem(400, "Bad Request", headerValidation.Message));
            }
            else if (_appOptions?.IsDevErrorPageEnabled == true)
            {
                // Development early-failure path (for example an attacher exception or a custom
                // exception handler set to null). Render diagnostics with the request context we
                // already have; the normal completion path below logs the single 500 line.
                RecordException(activity, ex);
                EnsureTraceIdentifier(request);
                var context = ElsieDevErrorContext.FromRequest(request, ex, routeTemplate);
                response = FromResult(ElsieDevErrorPageRenderer.ToResult(context, 500, _appOptions.DevErrorPage));
            }
            else
            {
                RecordException(activity, ex);
                var elapsedMs = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                ElsieMetrics.ActiveRequests.Add(-1);
                ElsieMetrics.RequestsTotal.Add(1, new KeyValuePair<string, object?>("status", 500));
                ElsieMetrics.RequestDuration.Record(
                    elapsedMs,
                    new KeyValuePair<string, object?>("method", request.Method),
                    new KeyValuePair<string, object?>("status", 500),
                    new KeyValuePair<string, object?>("route", routeTag));
                CompleteActivity(activity, request, routeTag, 500, elapsedMs);
                LogUnhandledException(request, routeTag, ex, traceId);
                throw;
            }
        }

        if (_serverOptions.EnableResponseCompression)
        {
            response = ResponseCompression.MaybeCompress(request, response, _serverOptions.CompressionMinBodyBytes);
        }

        var durationMs = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        ElsieMetrics.ActiveRequests.Add(-1);
        ElsieMetrics.RequestsTotal.Add(1, new KeyValuePair<string, object?>("status", response.StatusCode));
        ElsieMetrics.RequestDuration.Record(
            durationMs,
            new KeyValuePair<string, object?>("method", request.Method),
            new KeyValuePair<string, object?>("status", response.StatusCode),
            new KeyValuePair<string, object?>("route", routeTag));

        var responseBytes = response.Body?.Length ?? 0;
        if (responseBytes > 0)
        {
            ElsieMetrics.ResponseBytesWritten.Add(responseBytes);
        }

        CompleteActivity(activity, request, routeTag, response.StatusCode, durationMs);

        // Always echo the request id on the configured response header.
        if (!string.IsNullOrEmpty(request.TraceIdentifier))
        {
            response.Headers.Set(_serverOptions.RequestId.HeaderName, request.TraceIdentifier!);
        }

        // RFC 9110 §6.6.1: an origin server sends Date on every response (HTTP/1.1, /2 and /3).
        if (!response.Headers.Contains("Date"))
        {
            response.Headers.Set("Date", DateTimeOffset.UtcNow.ToString("R", CultureInfo.InvariantCulture));
        }

        if (activity is not null)
        {
            // W3C response propagation
            if (!response.Headers.Contains("traceparent"))
            {
                response.Headers.Set(
                    "traceparent",
                    $"00-{activity.TraceId}-{activity.SpanId}-{(activity.Recorded ? "01" : "00")}");
            }

            if (!string.IsNullOrEmpty(activity.TraceStateString) &&
                !response.Headers.Contains("tracestate"))
            {
                response.Headers.Set("tracestate", activity.TraceStateString);
            }
        }

        LogCompletion(request, routeTag, response.StatusCode, durationMs, responseBytes, traceId);
        return response;
    }

    private async Task<ElsieHttpResponse> ProcessCoreAsync(
        ElsieRequest request,
        CancellationToken cancellationToken)
    {
        if (_features.OpenApi is not null &&
            (request.Method.Equals("GET", StringComparison.OrdinalIgnoreCase) ||
             request.Method.Equals("HEAD", StringComparison.OrdinalIgnoreCase)))
        {
            var docPath = Normalize(_features.OpenApi.DocumentPath);
            if (string.Equals(request.Path, docPath, StringComparison.OrdinalIgnoreCase) &&
                _features.OpenApiJson is not null)
            {
                return FromResult(ElsieResult.Bytes(_features.OpenApiJson, "application/json; charset=utf-8"));
            }

            if (!string.IsNullOrWhiteSpace(_features.OpenApi.UiPath) &&
                string.Equals(request.Path, Normalize(_features.OpenApi.UiPath!), StringComparison.OrdinalIgnoreCase) &&
                _features.OpenApiUiHtml is not null)
            {
                return FromResult(ElsieResult.Bytes(_features.OpenApiUiHtml, "text/html; charset=utf-8"));
            }

            // Offline Scalar: the bundled standalone bundle is served next to the UI page.
            var standalonePath = Normalize(_features.OpenApi.UiPath!.TrimEnd('/') + "/standalone.js");
            if (string.Equals(request.Path, standalonePath, StringComparison.OrdinalIgnoreCase) &&
                _features.OpenApiUiStandaloneJs is not null)
            {
                return FromResult(ElsieResult.Bytes(
                    _features.OpenApiUiStandaloneJs,
                    "application/javascript; charset=utf-8"));
            }
        }

        foreach (var attacher in _attachers)
        {
            await attacher.AttachAsync(request, cancellationToken).ConfigureAwait(false);
        }

        var outcome = await _dispatcher.DispatchAsync(request, cancellationToken).ConfigureAwait(false);
        return ElsieHttpResponse.FromDispatch(outcome) ?? FromResult(ElsieResult.NotFound());
    }

    public static ElsieHttpResponse FromResult(ElsieResult result) =>
        ElsieHttpResponse.FromDispatch(ElsieDispatchResult.Handled(result, new ElsieResponse()))!;

    private string? ResolveRouteTemplate(ElsieRequest request)
    {
        if (!string.IsNullOrEmpty(request.RouteTemplate))
        {
            return request.RouteTemplate;
        }

        var template = _dispatcher.ResolveRouteTemplate(request.Method, request.Path);
        if (template is not null)
        {
            return template;
        }

        if (_features.OpenApi is not null &&
            (request.Method.Equals("GET", StringComparison.OrdinalIgnoreCase) ||
             request.Method.Equals("HEAD", StringComparison.OrdinalIgnoreCase)))
        {
            var docPath = Normalize(_features.OpenApi.DocumentPath);
            if (string.Equals(request.Path, docPath, StringComparison.OrdinalIgnoreCase))
            {
                return docPath;
            }

            if (!string.IsNullOrWhiteSpace(_features.OpenApi.UiPath))
            {
                var uiPath = Normalize(_features.OpenApi.UiPath!);
                if (string.Equals(request.Path, uiPath, StringComparison.OrdinalIgnoreCase))
                {
                    return uiPath;
                }

                var standalonePath = Normalize(_features.OpenApi.UiPath!.TrimEnd('/') + "/standalone.js");
                if (string.Equals(request.Path, standalonePath, StringComparison.OrdinalIgnoreCase))
                {
                    return standalonePath;
                }
            }
        }

        return null;
    }

    private void EnsureTraceIdentifier(ElsieRequest request)
    {
        var idOptions = _serverOptions.RequestId;
        if (!string.IsNullOrWhiteSpace(request.TraceIdentifier))
        {
            if (!IsSafeTraceId(request.TraceIdentifier))
            {
                request.TraceIdentifier = Guid.NewGuid().ToString("N");
            }

            return;
        }

        if (idOptions.AcceptIncomingHeader)
        {
            var incoming = request.GetHeader(idOptions.HeaderName);
            if (string.IsNullOrWhiteSpace(incoming)
                && idOptions.AcceptCorrelationIdHeader
                && !string.Equals(idOptions.HeaderName, "X-Correlation-Id", StringComparison.OrdinalIgnoreCase))
            {
                incoming = request.GetHeader("X-Correlation-Id");
            }

            if (!string.IsNullOrWhiteSpace(incoming))
            {
                incoming = incoming.Trim();
                if (IsSafeTraceId(incoming))
                {
                    request.TraceIdentifier = incoming;
                    return;
                }
            }
        }

        request.TraceIdentifier = Guid.NewGuid().ToString("N");
    }

    /// <summary>Reject CR/LF/NUL and oversized ids so echo into a header cannot inject headers.</summary>
    private static bool IsSafeTraceId(string value)
    {
        if (value.Length is 0 or > 128)
        {
            return false;
        }

        foreach (var c in value)
        {
            if (char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.' or ':')
            {
                continue;
            }

            return false;
        }

        return true;
    }

    private static void CompleteActivity(
        Activity? activity,
        ElsieRequest request,
        string routeTag,
        int statusCode,
        double durationMs)
    {
        if (activity is null)
        {
            return;
        }

        activity.DisplayName = $"{request.Method} {routeTag}";
        activity.SetTag("http.method", request.Method);
        activity.SetTag("http.request.method", request.Method);
        activity.SetTag("http.route", routeTag);
        activity.SetTag("http.status_code", statusCode);
        activity.SetTag("http.response.status_code", statusCode);
        activity.SetTag("elsie.duration_ms", Math.Round(durationMs, 3));
        if (statusCode >= 500)
        {
            activity.SetStatus(ActivityStatusCode.Error, $"HTTP {statusCode}");
        }
    }

    private static void RecordException(Activity? activity, Exception ex)
    {
        if (activity is null)
        {
            return;
        }

        activity.SetStatus(ActivityStatusCode.Error, ex.Message);
        activity.AddEvent(new ActivityEvent("exception", tags: new ActivityTagsCollection
        {
            ["exception.type"] = ex.GetType().FullName ?? ex.GetType().Name,
            ["exception.message"] = ex.Message,
            ["exception.stacktrace"] = ex.ToString()
        }));
    }

    private bool AccessLogEnabled =>
        _serverOptions.LogRequests && _serverOptions.RequestLog.Enabled;

    private void LogUnhandledException(ElsieRequest request, string routeTag, Exception ex, string traceId)
    {
        if (!AccessLogEnabled)
        {
            return;
        }

        var minimum = EffectiveMinimumLevel();
        if (minimum == LogLevel.None || LogLevel.Error < minimum)
        {
            return;
        }

        _logger.Log(
            LogLevel.Error,
            ex,
            "HTTP {Method} {Route} unhandled exception request_id={RequestId} trace_id={TraceId}",
            request.Method,
            routeTag,
            request.TraceIdentifier ?? string.Empty,
            traceId);
    }

    private void LogCompletion(
        ElsieRequest request,
        string routeTag,
        int statusCode,
        double durationMs,
        int responseBytes,
        string traceId)
    {
        if (!AccessLogEnabled)
        {
            return;
        }

        var options = _serverOptions.RequestLog;
        var minimum = EffectiveMinimumLevel();
        if (minimum == LogLevel.None)
        {
            return;
        }

        var level = LogLevel.Information;
        if (options.SlowRequestWarningThreshold is { } threshold
            && threshold > TimeSpan.Zero
            && durationMs >= threshold.TotalMilliseconds)
        {
            level = LogLevel.Warning;
        }

        if (level < minimum)
        {
            return;
        }

        _logger.Log(
            level,
            "HTTP {Method} {Route} {StatusCode} {DurationMs}ms bytes={ResponseBytes} request_id={RequestId} trace_id={TraceId} query={QueryString} headers={Headers}",
            request.Method,
            routeTag,
            statusCode,
            Math.Round(durationMs, 3),
            responseBytes,
            request.TraceIdentifier ?? string.Empty,
            traceId,
            options.IncludeQueryString ? request.QueryString : null,
            options.IncludeHeaders ? FormatHeaders(request) : null);

        _console?.WriteRequestLine(request.Method, routeTag, statusCode, durationMs, level);
    }

    private LogLevel EffectiveMinimumLevel()
    {
        var configured = _serverOptions.RequestLog.MinimumLevel;
        return _configuredMinimumLevel > configured ? _configuredMinimumLevel : configured;
    }

    private static string FormatHeaders(ElsieRequest request)
    {
        var sb = new StringBuilder();
        foreach (var (name, value) in request.Headers)
        {
            if (sb.Length > 0)
            {
                sb.Append("; ");
            }

            sb.Append(name).Append('=');
            if (IsSensitiveHeader(name))
            {
                sb.Append("[redacted]");
            }
            else
            {
                sb.Append(value.Replace('\r', ' ').Replace('\n', ' '));
            }
        }

        return sb.ToString();
    }

    private static bool IsSensitiveHeader(string name) =>
        name.Equals("Authorization", StringComparison.OrdinalIgnoreCase)
        || name.Equals("Proxy-Authorization", StringComparison.OrdinalIgnoreCase)
        || name.Equals("Cookie", StringComparison.OrdinalIgnoreCase)
        || name.Equals("Set-Cookie", StringComparison.OrdinalIgnoreCase)
        || name.Equals("X-Api-Key", StringComparison.OrdinalIgnoreCase)
        || name.Equals("Api-Key", StringComparison.OrdinalIgnoreCase)
        || name.Equals("X-Auth-Token", StringComparison.OrdinalIgnoreCase);

    private static string Normalize(string path) =>
        path.StartsWith('/') ? path : "/" + path;

    private sealed class RequestLogScope : IReadOnlyList<KeyValuePair<string, object?>>
    {
        private readonly KeyValuePair<string, object?>[] _values;

        public RequestLogScope(string requestId, string method, string route, string traceId)
        {
            _values =
            [
                new KeyValuePair<string, object?>("RequestId", requestId),
                new KeyValuePair<string, object?>("Method", method),
                new KeyValuePair<string, object?>("Route", route),
                new KeyValuePair<string, object?>("TraceId", traceId)
            ];
        }

        public int Count => _values.Length;

        public KeyValuePair<string, object?> this[int index] => _values[index];

        public IEnumerator<KeyValuePair<string, object?>> GetEnumerator() =>
            ((IEnumerable<KeyValuePair<string, object?>>)_values).GetEnumerator();

        IEnumerator IEnumerable.GetEnumerator() => _values.GetEnumerator();

        public override string ToString() =>
            $"RequestId={_values[0].Value} Method={_values[1].Value} Route={_values[2].Value} TraceId={_values[3].Value}";
    }
}
