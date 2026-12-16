using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Text;
using Elsie.Routing;

namespace Elsie.Diagnostics;

internal sealed class ElsieDevErrorContext
{
    public required Exception Exception { get; init; }
    public string? Method { get; init; }
    public string? Path { get; init; }
    public string? QueryString { get; init; }
    public string? Scheme { get; init; }
    public string? Host { get; init; }
    public string? Protocol { get; init; }
    public string? RemoteIp { get; init; }
    public string? RequestId { get; init; }
    public IReadOnlyList<KeyValuePair<string, string>> Headers { get; init; } = Array.Empty<KeyValuePair<string, string>>();
    public string? RouteMethod { get; init; }
    public string? RouteTemplate { get; init; }
    public string? HandlerName { get; init; }
    public string? EndpointName { get; init; }
    public bool Routed { get; init; }

    public static ElsieDevErrorContext FromContext(ElsieContext context, Exception exception)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(exception);
        var request = context.Request;
        var endpoint = context.Endpoint;
        return new ElsieDevErrorContext
        {
            Exception = exception,
            Method = request.Method,
            Path = request.Path,
            QueryString = request.QueryString,
            Scheme = request.Scheme,
            Host = request.Host,
            Protocol = request.Protocol,
            RemoteIp = request.RemoteIp,
            RequestId = request.TraceIdentifier,
            Headers = SnapshotHeaders(request),
            RouteMethod = endpoint?.Method ?? (request.RouteTemplate is null ? null : request.Method),
            RouteTemplate = endpoint?.Template ?? request.RouteTemplate,
            HandlerName = endpoint?.HandlerName ?? endpoint?.Handler.Method.Name,
            EndpointName = endpoint?.Name,
            Routed = endpoint is not null || request.RouteTemplate is not null
        };
    }

    public static ElsieDevErrorContext FromRequest(
        ElsieRequest request,
        Exception exception,
        string? routeTemplate = null,
        RouteDescriptor? endpoint = null)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(exception);
        return new ElsieDevErrorContext
        {
            Exception = exception,
            Method = request.Method,
            Path = request.Path,
            QueryString = request.QueryString,
            Scheme = request.Scheme,
            Host = request.Host,
            Protocol = request.Protocol,
            RemoteIp = request.RemoteIp,
            RequestId = request.TraceIdentifier,
            Headers = SnapshotHeaders(request),
            RouteMethod = endpoint?.Method ?? (routeTemplate is null ? null : request.Method),
            RouteTemplate = endpoint?.Template ?? routeTemplate ?? request.RouteTemplate,
            HandlerName = endpoint?.HandlerName ?? endpoint?.Handler.Method.Name,
            EndpointName = endpoint?.Name,
            Routed = endpoint is not null || routeTemplate is not null || request.RouteTemplate is not null
        };
    }

    private static IReadOnlyList<KeyValuePair<string, string>> SnapshotHeaders(ElsieRequest request)
    {
        var headers = new List<KeyValuePair<string, string>>();
        foreach (var name in request.Headers.Keys)
        {
            var values = request.GetHeaderValues(name);
            var value = values.Count == 0 ? string.Empty : string.Join(", ", values);
            headers.Add(new KeyValuePair<string, string>(name, value));
        }

        headers.Sort(static (a, b) => string.Compare(a.Key, b.Key, StringComparison.OrdinalIgnoreCase));
        return headers;
    }
}

/// <summary>Renders the self-contained Development-only HTML diagnostics page.</summary>
internal static class ElsieDevErrorPageRenderer
{
    private static readonly ConcurrentDictionary<string, CachedSource> SourceCache =
        new(StringComparer.Ordinal);

    private sealed record CachedSource(string[]? Lines);

    internal sealed record SourceSnippetLine(int Number, string Text, bool IsError);

    internal static ElsieResult ToResult(
        ElsieDevErrorContext context,
        int statusCode = 500,
        ElsieDevErrorPageOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(context);
        var html = Render(context, options);
        return ElsieResult.Html(html, statusCode)
            .WithHeader("Cache-Control", "no-store")
            .WithHeader("X-Content-Type-Options", "nosniff");
    }

    internal static string Render(ElsieDevErrorContext context, ElsieDevErrorPageOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(context);
        options ??= new ElsieDevErrorPageOptions();
        var sb = new StringBuilder(16 * 1024);
        var ex = context.Exception;
        var typeName = ex.GetType().FullName ?? ex.GetType().Name;

        sb.Append("<!DOCTYPE html>\n<html lang=\"en\">\n<head>\n<meta charset=\"utf-8\" />\n");
        sb.Append("<meta name=\"viewport\" content=\"width=device-width, initial-scale=1\" />\n");
        sb.Append("<meta name=\"color-scheme\" content=\"light dark\" />\n");
        sb.Append("<title>").Append(E(typeName)).Append(" — Elsie Development Error</title>\n");
        sb.Append("<style>").Append(Css).Append("</style>\n</head>\n<body>\n<main class=\"page\">\n");

        sb.Append("<header class=\"hero\">\n");
        sb.Append("<div class=\"eyebrow\"><span class=\"dot\"></span>Elsie Development Error</div>\n");
        sb.Append("<h1>Unhandled exception</h1>\n");
        sb.Append("<div class=\"exception-type\">").Append(E(typeName)).Append("</div>\n");
        sb.Append("<div class=\"exception-message\">").Append(E(ex.Message)).Append("</div>\n");
        sb.Append("<div class=\"dev-note\">This page only appears in Development.</div>\n");
        sb.Append("</header>\n");

        sb.Append("<section class=\"card\">\n<h2>Request</h2>\n<dl class=\"facts\">\n");
        AppendFact(sb, "Method", context.Method);
        AppendFact(sb, "Path", context.Path);
        AppendFact(sb, "Query", string.IsNullOrEmpty(context.QueryString) ? "(empty)" : context.QueryString);
        if (!string.IsNullOrEmpty(context.Scheme) || !string.IsNullOrEmpty(context.Host))
        {
            AppendFact(sb, "URL", $"{context.Scheme ?? "http"}://{context.Host}{(context.Path ?? string.Empty)}{context.QueryString}");
        }

        AppendFact(sb, "Protocol", context.Protocol);
        AppendFact(sb, "Remote IP", context.RemoteIp);
        AppendFact(sb, "Request ID", string.IsNullOrWhiteSpace(context.RequestId) ? "(not assigned)" : context.RequestId);
        sb.Append("</dl>\n");

        sb.Append("<h3>Headers</h3>\n");
        if (context.Headers.Count == 0)
        {
            sb.Append("<p class=\"muted\">No request headers.</p>\n");
        }
        else
        {
            sb.Append("<div class=\"table-wrap\"><table class=\"headers\"><thead><tr><th>Name</th><th>Value</th></tr></thead><tbody>\n");
            foreach (var (name, value) in context.Headers)
            {
                var sensitive = IsSensitiveHeader(name);
                sb.Append("<tr><td class=\"header-name\">").Append(E(name)).Append("</td><td>");
                if (sensitive)
                {
                    sb.Append("<span class=\"redacted\">[redacted]</span>");
                }
                else
                {
                    sb.Append(E(value));
                }

                sb.Append("</td></tr>\n");
            }

            sb.Append("</tbody></table></div>\n");
        }

        sb.Append("</section>\n");

        sb.Append("<section class=\"card\">\n<h2>Route</h2>\n<dl class=\"facts\">\n");
        if (context.Routed)
        {
            AppendFact(sb, "Route", string.IsNullOrWhiteSpace(context.RouteMethod)
                ? context.RouteTemplate
                : $"{context.RouteMethod} {context.RouteTemplate}");
            AppendFact(sb, "Handler", context.HandlerName);
            AppendFact(sb, "Endpoint name", string.IsNullOrWhiteSpace(context.EndpointName) ? "(none)" : context.EndpointName);
        }
        else
        {
            AppendFact(sb, "Route", "(no route matched — failure before or outside routing)");
            AppendFact(sb, "Handler", "(none)");
            AppendFact(sb, "Endpoint name", "(none)");
        }

        sb.Append("</dl>\n</section>\n");

        sb.Append("<section class=\"card\">\n<h2>Exception</h2>\n");
        RenderException(sb, ex, "Exception", 0, options);
        RenderInnerExceptions(sb, ex, 1, options);
        sb.Append("</section>\n");

        sb.Append("<footer class=\"footer\">Generated by Elsie in Development. Everything from the request and exception is HTML-encoded.</footer>\n");
        sb.Append("</main>\n</body>\n</html>\n");
        return sb.ToString();
    }

    private static void RenderInnerExceptions(StringBuilder sb, Exception exception, int depth, ElsieDevErrorPageOptions options)
    {
        if (depth > 16)
        {
            return;
        }

        if (exception is AggregateException aggregate)
        {
            var index = 1;
            foreach (var inner in aggregate.InnerExceptions)
            {
                RenderException(sb, inner, $"Inner exception {index} (from AggregateException)", depth, options);
                RenderInnerExceptions(sb, inner, depth + 1, options);
                index++;
            }

            return;
        }

        if (exception.InnerException is { } nested)
        {
            RenderException(sb, nested, "Inner exception", depth, options);
            RenderInnerExceptions(sb, nested, depth + 1, options);
        }
    }

    private static void RenderException(
        StringBuilder sb,
        Exception exception,
        string label,
        int depth,
        ElsieDevErrorPageOptions options)
    {
        var typeName = exception.GetType().FullName ?? exception.GetType().Name;
        sb.Append("<div class=\"exception-block depth-").Append(depth).Append("\">\n");
        sb.Append("<div class=\"exception-label\">").Append(E(label)).Append("</div>\n");
        sb.Append("<div class=\"exception-type sub\">").Append(E(typeName)).Append("</div>\n");
        sb.Append("<div class=\"exception-message\">").Append(E(exception.Message)).Append("</div>\n");

        var stack = exception.StackTrace;
        if (string.IsNullOrWhiteSpace(stack))
        {
            sb.Append("<p class=\"muted\">No stack trace captured for this exception.</p>\n");
        }
        else
        {
            sb.Append("<h3>Stack trace</h3>\n<div class=\"stack\">\n");
            var lines = stack.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Split('\n');
            foreach (var rawLine in lines)
            {
                var line = rawLine.TrimEnd();
                if (line.Trim().Length == 0)
                {
                    continue;
                }

                var parsed = ParseFrame(line);
                if (parsed is null)
                {
                    sb.Append("<div class=\"frame system\"><span class=\"frame-text\">")
                        .Append(E(line.Trim()))
                        .Append("</span></div>\n");
                    continue;
                }

                sb.Append("<div class=\"frame");
                if (parsed.IsElsie)
                {
                    sb.Append(" elsie-frame");
                }

                sb.Append("\"><div class=\"frame-text\">").Append(E(parsed.Display)).Append("</div>\n");
                if (parsed.FilePath is not null && parsed.LineNumber is { } frameLine)
                {
                    sb.Append("<div class=\"frame-location\">").Append(E(parsed.FilePath)).Append(':')
                        .Append(frameLine.ToString(CultureInfo.InvariantCulture)).Append("</div>\n");
                    var snippet = GetSourceSnippet(parsed.FilePath, frameLine, options);
                    if (snippet is not null && snippet.Count > 0)
                    {
                        sb.Append("<pre class=\"source\">");
                        foreach (var sourceLine in snippet)
                        {
                            sb.Append("<span class=\"source-line");
                            if (sourceLine.IsError)
                            {
                                sb.Append(" highlighted");
                            }

                            sb.Append("\"><span class=\"line-number\">")
                                .Append(sourceLine.Number.ToString(CultureInfo.InvariantCulture).PadLeft(4))
                                .Append("</span> ").Append(E(sourceLine.Text)).Append("</span>");
                        }

                        sb.Append("</pre>\n");
                    }
                }

                sb.Append("</div>\n");
            }

            sb.Append("</div>\n");
        }

        sb.Append("</div>\n");
    }

    private sealed record ParsedFrame(string Display, string? FilePath, int? LineNumber, bool IsElsie);

    private static ParsedFrame? ParseFrame(string line)
    {
        var trimmed = line.TrimStart();
        if (!trimmed.StartsWith("at ", StringComparison.Ordinal))
        {
            return null;
        }

        var display = line;
        string? filePath = null;
        int? lineNumber = null;
        var inIdx = line.LastIndexOf(" in ", StringComparison.Ordinal);
        if (inIdx > 0)
        {
            var location = line[(inIdx + 4)..].Trim();
            var lineMarker = location.LastIndexOf(":line ", StringComparison.Ordinal);
            if (lineMarker > 0 &&
                int.TryParse(
                    location[(lineMarker + 6)..].Trim(),
                    NumberStyles.Integer,
                    CultureInfo.InvariantCulture,
                    out var parsedLine))
            {
                filePath = location[..lineMarker].Trim();
                lineNumber = parsedLine;
            }
        }

        return new ParsedFrame(display, filePath, lineNumber, IsElsieFrame(line, filePath));
    }

    private static bool IsElsieFrame(string line, string? filePath)
    {
        if (!string.IsNullOrEmpty(filePath) &&
            (filePath.Contains("/src/Elsie/", StringComparison.OrdinalIgnoreCase) ||
             filePath.Contains("\\src\\Elsie\\", StringComparison.OrdinalIgnoreCase)))
        {
            return true;
        }

        var trimmed = line.TrimStart();
        if (!trimmed.StartsWith("at ", StringComparison.Ordinal))
        {
            return false;
        }

        var method = trimmed[3..];
        var paren = method.IndexOf('(');
        if (paren >= 0)
        {
            method = method[..paren];
        }

        if (!method.StartsWith("Elsie.", StringComparison.Ordinal))
        {
            return false;
        }

        // Test assemblies use Elsie.* namespaces too; do not mark test code as framework frames.
        return !method.StartsWith("Elsie.Tests.", StringComparison.Ordinal)
            && !method.StartsWith("Elsie.Web.Tests.", StringComparison.Ordinal)
            && !method.Contains(".Tests.", StringComparison.Ordinal);
    }

    internal static IReadOnlyList<SourceSnippetLine>? GetSourceSnippet(
        string path,
        int lineNumber,
        ElsieDevErrorPageOptions? options = null)
    {
        if (string.IsNullOrWhiteSpace(path) || lineNumber <= 0)
        {
            return null;
        }

        options ??= new ElsieDevErrorPageOptions();
        var before = Math.Clamp(options.SourceLinesBefore, 0, 50);
        var after = Math.Clamp(options.SourceLinesAfter, 0, 50);
        var cached = SourceCache.GetOrAdd(path, static key => LoadSource(key));
        if (cached.Lines is null || cached.Lines.Length == 0)
        {
            return null;
        }

        var lines = cached.Lines;
        if (lineNumber > lines.Length)
        {
            return null;
        }

        var start = Math.Max(1, lineNumber - before);
        var end = Math.Min(lines.Length, lineNumber + after);
        var result = new List<SourceSnippetLine>(end - start + 1);
        for (var number = start; number <= end; number++)
        {
            result.Add(new SourceSnippetLine(number, lines[number - 1], number == lineNumber));
        }

        return result;
    }

    private static CachedSource LoadSource(string path)
    {
        try
        {
            const long maxBytes = 2 * 1024 * 1024;
            var info = new FileInfo(path);
            if (!info.Exists || info.Length > maxBytes)
            {
                return new CachedSource(null);
            }

            return new CachedSource(File.ReadAllLines(path));
        }
        catch
        {
            // Missing, unreadable, locked, or otherwise inaccessible source files degrade to plain text.
            return new CachedSource(null);
        }
    }

    internal static void ClearSourceCache() => SourceCache.Clear();

    internal static bool IsSensitiveHeader(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return false;
        }

        var lower = name.Trim().ToLowerInvariant();
        if (lower is "cookie" or "set-cookie" or "authorization" or "proxy-authorization"
            or "x-api-key" or "api-key" or "apikey" or "x-auth-token" or "x-access-token"
            or "x-csrf-token" or "x-xsrf-token" or "x-session-id" or "x-session-token"
            or "x-secret" or "x-amz-security-token")
        {
            return true;
        }

        return lower.Contains("authorization", StringComparison.Ordinal)
            || lower.Contains("cookie", StringComparison.Ordinal)
            || lower.Contains("api-key", StringComparison.Ordinal)
            || lower.Contains("apikey", StringComparison.Ordinal)
            || lower.Contains("api_key", StringComparison.Ordinal)
            || lower.Contains("token", StringComparison.Ordinal)
            || lower.Contains("secret", StringComparison.Ordinal)
            || lower.Contains("password", StringComparison.Ordinal)
            || lower.Contains("passwd", StringComparison.Ordinal)
            || lower.Contains("credential", StringComparison.Ordinal)
            || lower.Contains("session-id", StringComparison.Ordinal)
            || lower.Contains("session-key", StringComparison.Ordinal);
    }

    private static void AppendFact(StringBuilder sb, string label, string? value)
    {
        sb.Append("<dt>").Append(E(label)).Append("</dt><dd>")
            .Append(E(string.IsNullOrWhiteSpace(value) ? "(none)" : value))
            .Append("</dd>\n");
    }

    private static string E(string? value) => WebUtility.HtmlEncode(value ?? string.Empty);

    private const string Css = """
:root {
  color-scheme: light dark;
  --bg: #f4f6f9;
  --panel: #ffffff;
  --panel-alt: #f8fafc;
  --text: #172033;
  --muted: #5c6880;
  --border: #dce2ec;
  --accent: #b42318;
  --accent-soft: #fef1f0;
  --elsie: #0b5cad;
  --elsie-soft: #eaf3ff;
  --code-bg: #f5f7fb;
  --source-hl: #fff1b8;
  --shadow: 0 10px 30px rgba(23, 32, 51, 0.08);
}
@media (prefers-color-scheme: dark) {
  :root {
    --bg: #10141c;
    --panel: #171d28;
    --panel-alt: #1c2431;
    --text: #e7edf7;
    --muted: #97a6bd;
    --border: #2a3547;
    --accent: #ff8a80;
    --accent-soft: #321b1d;
    --elsie: #7cc4ff;
    --elsie-soft: #13273d;
    --code-bg: #111722;
    --source-hl: #403818;
    --shadow: 0 14px 36px rgba(0, 0, 0, 0.35);
  }
}
* { box-sizing: border-box; }
html { background: var(--bg); }
body {
  margin: 0;
  background: var(--bg);
  color: var(--text);
  font-family: "Segoe UI", system-ui, -apple-system, BlinkMacSystemFont, "Helvetica Neue", Arial, sans-serif;
  font-size: 15px;
  line-height: 1.55;
}
.page { width: min(1120px, calc(100% - 32px)); margin: 28px auto 48px; }
.hero {
  background: var(--panel);
  border: 1px solid var(--border);
  border-top: 4px solid var(--accent);
  border-radius: 12px;
  padding: 22px 26px;
  box-shadow: var(--shadow);
}
.eyebrow { display: flex; align-items: center; gap: 8px; color: var(--muted); font-size: 12px; font-weight: 700; letter-spacing: .08em; text-transform: uppercase; }
.dot { width: 9px; height: 9px; border-radius: 50%; background: var(--accent); display: inline-block; }
h1 { margin: 8px 0 10px; font-size: 28px; line-height: 1.15; letter-spacing: -0.02em; }
h2 { margin: 0 0 12px; font-size: 16px; letter-spacing: .01em; }
h3 { margin: 18px 0 8px; font-size: 13px; color: var(--muted); text-transform: uppercase; letter-spacing: .06em; }
.exception-type { font-family: ui-monospace, SFMono-Regular, Menlo, Consolas, "Liberation Mono", monospace; font-weight: 600; color: var(--accent); overflow-wrap: anywhere; }
.exception-type.sub { font-size: 14px; margin: 4px 0; }
.exception-message { margin-top: 8px; white-space: pre-wrap; overflow-wrap: anywhere; font-size: 16px; }
.dev-note { display: inline-block; margin-top: 14px; padding: 4px 10px; border-radius: 999px; background: var(--elsie-soft); color: var(--elsie); font-size: 12px; font-weight: 600; }
.card { margin-top: 16px; padding: 18px 22px; background: var(--panel); border: 1px solid var(--border); border-radius: 12px; box-shadow: var(--shadow); }
.facts { display: grid; grid-template-columns: minmax(110px, 160px) 1fr; gap: 6px 16px; margin: 0; }
.facts dt { color: var(--muted); font-size: 12px; font-weight: 700; text-transform: uppercase; letter-spacing: .05em; padding-top: 2px; }
.facts dd { margin: 0; font-family: ui-monospace, SFMono-Regular, Menlo, Consolas, "Liberation Mono", monospace; overflow-wrap: anywhere; }
.muted { color: var(--muted); }
.table-wrap { overflow-x: auto; border: 1px solid var(--border); border-radius: 8px; }
table.headers { width: 100%; border-collapse: collapse; font-family: ui-monospace, SFMono-Regular, Menlo, Consolas, "Liberation Mono", monospace; font-size: 13px; }
table.headers th { text-align: left; padding: 8px 10px; background: var(--panel-alt); border-bottom: 1px solid var(--border); color: var(--muted); font-size: 11px; text-transform: uppercase; letter-spacing: .06em; }
table.headers td { padding: 7px 10px; border-bottom: 1px solid var(--border); vertical-align: top; overflow-wrap: anywhere; }
table.headers tr:last-child td { border-bottom: 0; }
.header-name { font-weight: 600; white-space: nowrap; }
.redacted { color: var(--accent); font-style: italic; }
.exception-block { margin-top: 12px; padding: 14px 16px; border: 1px solid var(--border); border-left: 3px solid var(--accent); border-radius: 8px; background: var(--panel-alt); }
.exception-block.depth-1 { margin-left: 16px; }
.exception-block.depth-2, .exception-block.depth-3 { margin-left: 28px; }
.exception-label { font-size: 11px; color: var(--muted); text-transform: uppercase; letter-spacing: .07em; font-weight: 700; }
.stack { display: grid; gap: 6px; }
.frame { padding: 8px 10px; border: 1px solid var(--border); border-radius: 7px; background: var(--code-bg); font-family: ui-monospace, SFMono-Regular, Menlo, Consolas, "Liberation Mono", monospace; font-size: 12.5px; }
.frame.elsie-frame { border-color: var(--elsie); background: var(--elsie-soft); }
.frame.elsie-frame .frame-text { color: var(--elsie); font-weight: 600; }
.frame.system { color: var(--muted); }
.frame-text { white-space: pre-wrap; overflow-wrap: anywhere; }
.frame-location { margin-top: 4px; color: var(--muted); font-size: 12px; overflow-wrap: anywhere; }
pre.source { margin: 8px 0 0; padding: 8px 0; overflow-x: auto; border: 1px solid var(--border); border-radius: 6px; background: var(--panel); font-family: ui-monospace, SFMono-Regular, Menlo, Consolas, "Liberation Mono", monospace; font-size: 12.5px; line-height: 1.5; color: var(--text); }
.source-line { display: block; padding: 0 10px 0 0; white-space: pre; }
.source-line.highlighted { background: var(--source-hl); }
.line-number { display: inline-block; width: 4.5ch; padding-right: 12px; text-align: right; color: var(--muted); user-select: none; }
.footer { margin-top: 18px; color: var(--muted); font-size: 12px; text-align: center; }
@media (max-width: 640px) {
  .page { width: min(100% - 16px, 1120px); margin-top: 12px; }
  .hero, .card { padding: 16px; }
  .facts { grid-template-columns: 1fr; gap: 2px; }
  .facts dd { margin-bottom: 8px; }
}
""";
}
