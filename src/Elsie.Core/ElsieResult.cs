using System.Text;
using System.Text.Json;

namespace Elsie;

/// <summary>
/// Describes an HTTP response produced by an Elsie route handler.
/// </summary>
public sealed class ElsieResult
{
    private ElsieHeaders? _headers;

    private ElsieResult(
        int statusCode,
        string? contentType,
        ReadOnlyMemory<byte>? body,
        Func<Stream, CancellationToken, Task>? bodyWriter,
        ElsieHeaders? headers,
        Func<ElsieWebSocket, CancellationToken, Task>? webSocketHandler = null,
        IReadOnlyList<string>? webSocketSubprotocols = null)
    {
        StatusCode = statusCode;
        ContentType = contentType;
        Body = body;
        BodyWriter = bodyWriter;
        _headers = headers;
        WebSocketHandler = webSocketHandler;
        WebSocketSubprotocols = webSocketSubprotocols ?? Array.Empty<string>();
    }

    /// <summary>Gets the HTTP status code.</summary>
    public int StatusCode { get; }
    /// <summary>Gets the content type.</summary>
    public string? ContentType { get; }
    /// <summary>Gets the body.</summary>
    public ReadOnlyMemory<byte>? Body { get; }
    /// <summary>Gets the body writer.</summary>
    public Func<Stream, CancellationToken, Task>? BodyWriter { get; }

    /// <summary>When set, the host performs a WebSocket upgrade (status 101) and runs this handler.</summary>
    public Func<ElsieWebSocket, CancellationToken, Task>? WebSocketHandler { get; }

    /// <summary>Subprotocols the server accepts for this upgrade, in preference order.</summary>
    public IReadOnlyList<string> WebSocketSubprotocols { get; }

    /// <summary>Response headers. A fresh empty bag is returned when none were set, so callers can never mutate shared state.</summary>
    public ElsieHeaders Headers => _headers ?? new ElsieHeaders();

    /// <summary>The result's header bag without allocating an empty one for internal merge paths.</summary>
    internal ElsieHeaders? HeaderBag => _headers;

    /// <summary>True when the mapper created this result for the current request and it is not shared.</summary>
    internal bool Fresh { get; set; }

    /// <summary>Add a header to a result the mapper just created and no other caller can observe.</summary>
    internal ElsieResult AddHeaderInPlace(string name, string value)
    {
        (_headers ??= new ElsieHeaders()).Add(name, value);
        return this;
    }

    /// <summary>Status.</summary>
    public static ElsieResult Status(int statusCode) =>
        new(statusCode, contentType: null, body: null, bodyWriter: null, headers: null);

    /// <summary>No content.</summary>
    public static ElsieResult NoContent() => Status(204);

    /// <summary>Not modified.</summary>
    public static ElsieResult NotModified() => Status(304);

    /// <summary>Bad request.</summary>
    public static ElsieResult BadRequest(string? detail = null) =>
        Problem(400, title: "Bad Request", detail);

    /// <summary>Unauthorized.</summary>
    public static ElsieResult Unauthorized(string? detail = null) =>
        Problem(401, title: "Unauthorized", detail);

    /// <summary>Forbidden.</summary>
    public static ElsieResult Forbidden(string? detail = null) =>
        Problem(403, title: "Forbidden", detail);

    /// <summary>Not found.</summary>
    public static ElsieResult NotFound(string? detail = null) =>
        Problem(404, title: "Not Found", detail);

    /// <summary>Conflict.</summary>
    public static ElsieResult Conflict(string? detail = null) =>
        Problem(409, title: "Conflict", detail);

    /// <summary>
    /// RFC 9457 problem details JSON (<c>application/problem+json</c>). <paramref name="type"/>
    /// defaults to <c>about:blank</c>, <paramref name="title"/> defaults to the status reason phrase,
    /// and <paramref name="extensions"/> adds top-level extension members.
    /// </summary>
    public static ElsieResult Problem(
        int statusCode,
        string? title = null,
        string? detail = null,
        JsonSerializerOptions? options = null,
        string? instance = null,
        string? traceId = null,
        string? type = null,
        IReadOnlyDictionary<string, object?>? extensions = null)
    {
        var payload = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["type"] = string.IsNullOrWhiteSpace(type) ? "about:blank" : type,
            ["title"] = string.IsNullOrWhiteSpace(title) ? ElsieProblemTitles.Get(statusCode) : title,
            ["status"] = statusCode
        };
        if (!string.IsNullOrWhiteSpace(detail))
        {
            payload["detail"] = detail;
        }

        if (!string.IsNullOrWhiteSpace(instance))
        {
            payload["instance"] = instance;
        }

        if (!string.IsNullOrEmpty(traceId))
        {
            payload["traceId"] = traceId;
        }

        if (extensions is not null)
        {
            foreach (var (key, value) in extensions)
            {
                if (!string.IsNullOrWhiteSpace(key) && !payload.ContainsKey(key))
                {
                    payload[key] = value;
                }
            }
        }

        var bytes = JsonSerializer.SerializeToUtf8Bytes(payload, options ?? ElsieJson.DefaultOptions);
        return new(statusCode, "application/problem+json; charset=utf-8", bytes, bodyWriter: null, headers: null);
    }

    /// <summary>
    /// 400 RFC 9457 problem+json with an <c>errors</c> object extension (member → messages).
    /// </summary>
    public static ElsieResult ValidationProblem(
        IReadOnlyDictionary<string, string[]> errors,
        string? detail = null,
        JsonSerializerOptions? options = null,
        string? instance = null,
        string? traceId = null)
    {
        ArgumentNullException.ThrowIfNull(errors);
        var payload = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["type"] = "about:blank",
            ["title"] = "Validation Failed",
            ["status"] = 400,
            ["errors"] = errors
        };
        if (!string.IsNullOrWhiteSpace(detail))
        {
            payload["detail"] = detail;
        }

        if (!string.IsNullOrWhiteSpace(instance))
        {
            payload["instance"] = instance;
        }

        if (!string.IsNullOrEmpty(traceId))
        {
            payload["traceId"] = traceId;
        }

        var bytes = JsonSerializer.SerializeToUtf8Bytes(payload, options ?? ElsieJson.DefaultOptions);
        return new(400, "application/problem+json; charset=utf-8", bytes, bodyWriter: null, headers: null);
    }

    /// <summary>Text.</summary>
    public static ElsieResult Text(string text, int statusCode = 200, string contentType = "text/plain; charset=utf-8")
    {
        ArgumentNullException.ThrowIfNull(text);
        return new(statusCode, contentType, Encoding.UTF8.GetBytes(text), bodyWriter: null, headers: null);
    }

    /// <summary>Html.</summary>
    public static ElsieResult Html(string html, int statusCode = 200) =>
        Text(html, statusCode, "text/html; charset=utf-8");

    /// <summary>Bytes.</summary>
    public static ElsieResult Bytes(ReadOnlyMemory<byte> bytes, string contentType, int statusCode = 200) =>
        new(statusCode, contentType, bytes, bodyWriter: null, headers: null);

    /// <summary>Buffered file payload with optional Content-Disposition attachment name.</summary>
    public static ElsieResult File(ReadOnlyMemory<byte> bytes, string contentType, string? downloadName = null, int statusCode = 200)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(contentType);
        var result = new ElsieResult(statusCode, contentType, bytes, bodyWriter: null, headers: null);
        return downloadName is null ? result : result.WithHeader("Content-Disposition", ContentDisposition(downloadName));
    }

    /// <summary>Streamed file payload. Stream is disposed after write unless <paramref name="leaveOpen"/>.</summary>
    public static ElsieResult File(Stream stream, string contentType, string? downloadName = null, bool leaveOpen = false, int statusCode = 200)
    {
        ArgumentNullException.ThrowIfNull(stream);
        ArgumentException.ThrowIfNullOrWhiteSpace(contentType);
        var result = new ElsieResult(
            statusCode,
            contentType,
            body: null,
            bodyWriter: async (output, ct) =>
            {
                try
                {
                    await stream.CopyToAsync(output, ct).ConfigureAwait(false);
                }
                finally
                {
                    if (!leaveOpen)
                    {
                        await stream.DisposeAsync().ConfigureAwait(false);
                    }
                }
            },
            headers: null);
        return downloadName is null ? result : result.WithHeader("Content-Disposition", ContentDisposition(downloadName));
    }

    /// <summary>
    /// Serialize with framework defaults (<see cref="ElsieJson.DefaultOptions"/>) unless
    /// <paramref name="options"/> is provided. Prefer <see cref="ElsieContext.Json{T}"/> for app options.
    /// </summary>
    public static ElsieResult Json<T>(T value, int statusCode = 200, JsonSerializerOptions? options = null)
    {
        var payload = JsonSerializer.SerializeToUtf8Bytes(value, options ?? ElsieJson.DefaultOptions);
        return new(statusCode, "application/json; charset=utf-8", payload, bodyWriter: null, headers: null);
    }

    /// <summary>Stream.</summary>
    public static ElsieResult Stream(Func<Stream, CancellationToken, Task> writer, string contentType, int statusCode = 200)
    {
        ArgumentNullException.ThrowIfNull(writer);
        return new(statusCode, contentType, body: null, bodyWriter: writer, headers: null);
    }

    /// <summary>Writer-based <c>text/event-stream</c> response (works with in-memory hosts).</summary>
    public static ElsieResult ServerSentEvents(Func<ElsieSseWriter, CancellationToken, Task> writer, int statusCode = 200)
    {
        ArgumentNullException.ThrowIfNull(writer);
        var headers = new ElsieHeaders();
        headers.Set("Cache-Control", "no-cache");
        headers.Set("X-Accel-Buffering", "no");
        return new(
            statusCode,
            "text/event-stream",
            body: null,
            bodyWriter: async (stream, ct) =>
            {
                var sse = new ElsieSseWriter(stream);
                await writer(sse, ct).ConfigureAwait(false);
            },
            headers: headers);
    }

    /// <summary>
    /// Accept a WebSocket upgrade. The host writes <c>101 Switching Protocols</c> (negotiating one
    /// of <paramref name="supportedSubprotocols"/> when the client offers it) then runs
    /// <paramref name="handler"/> on the duplex connection.
    /// </summary>
    public static ElsieResult WebSocket(
        Func<ElsieWebSocket, CancellationToken, Task> handler,
        params string[] supportedSubprotocols)
    {
        ArgumentNullException.ThrowIfNull(handler);
        return new(
            101,
            contentType: null,
            body: null,
            bodyWriter: null,
            headers: null,
            webSocketHandler: handler,
            webSocketSubprotocols: supportedSubprotocols ?? []);
    }

    /// <summary>Creates a redirect response (302 by default, 301 when permanent).</summary>
    public static ElsieResult Redirect(string location, bool permanent = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(location);
        return RedirectCore(permanent ? 301 : 302, location);
    }

    /// <summary>Redirect temporary.</summary>
    public static ElsieResult RedirectTemporary(string location) => RedirectCore(307, location);

    /// <summary>Redirect permanent.</summary>
    public static ElsieResult RedirectPermanent(string location) => RedirectCore(308, location);

    /// <summary>Creates d.</summary>
    public static ElsieResult Created(string? location = null, object? body = null, JsonSerializerOptions? options = null)
    {
        ElsieResult result;
        if (body is null)
        {
            result = Status(201);
        }
        else
        {
            result = Json(body, statusCode: 201, options);
        }

        return location is null ? result : result.WithHeader("Location", location);
    }

    /// <summary>Accepted.</summary>
    public static ElsieResult Accepted(string? location = null, object? body = null, JsonSerializerOptions? options = null)
    {
        ElsieResult result;
        if (body is null)
        {
            result = Status(202);
        }
        else
        {
            result = Json(body, statusCode: 202, options);
        }

        return location is null ? result : result.WithHeader("Location", location);
    }

    /// <summary>
    /// 304 when <paramref name="ifNoneMatch"/> contains <paramref name="etag"/> (weak/strong tolerant strip of W/);
    /// otherwise returns <paramref name="whenModified"/> with ETag set.
    /// </summary>
    public static ElsieResult IfNoneMatch(string? ifNoneMatch, string etag, ElsieResult whenModified)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(etag);
        ArgumentNullException.ThrowIfNull(whenModified);

        if (EtagMatches(ifNoneMatch, etag))
        {
            return NotModified().WithHeader("ETag", etag);
        }

        return whenModified.WithHeader("ETag", etag);
    }

    /// <summary>Returns a copy of this result with an additional response header (Set semantics).</summary>
    public ElsieResult WithHeader(string name, string value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(value);
        var headers = _headers?.Clone() ?? new ElsieHeaders();
        headers.Set(name, value);
        return new(StatusCode, ContentType, Body, BodyWriter, headers, WebSocketHandler, WebSocketSubprotocols);
    }

    /// <summary>Returns a copy with a header value appended (Add semantics; existing values stay).</summary>
    public ElsieResult WithAddedHeader(string name, string value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(value);
        var headers = _headers?.Clone() ?? new ElsieHeaders();
        headers.Add(name, value);
        return new(StatusCode, ContentType, Body, BodyWriter, headers, WebSocketHandler, WebSocketSubprotocols);
    }

    /// <summary>Returns a copy with multiple headers set (Set semantics per key).</summary>
    public ElsieResult WithHeaders(IEnumerable<KeyValuePair<string, string>> headers)
    {
        ArgumentNullException.ThrowIfNull(headers);
        var bag = _headers?.Clone() ?? new ElsieHeaders();
        foreach (var (name, value) in headers)
        {
            bag.Set(name, value);
        }

        return new(StatusCode, ContentType, Body, BodyWriter, bag, WebSocketHandler, WebSocketSubprotocols);
    }

    /// <summary>With cookie.</summary>
    public ElsieResult WithCookie(string name, string value, ElsieCookieOptions? options = null)
    {
        var headers = _headers?.Clone() ?? new ElsieHeaders();
        headers.Add("Set-Cookie", ElsieCookieFormatter.FormatSetCookie(name, value, options));
        return new(StatusCode, ContentType, Body, BodyWriter, headers, WebSocketHandler, WebSocketSubprotocols);
    }

    private static ElsieResult RedirectCore(int status, string location)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(location);
        var headers = new ElsieHeaders();
        headers.Set("Location", location);
        return new(status, contentType: null, body: null, bodyWriter: null, headers);
    }

    private static string ContentDisposition(string downloadName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(downloadName);
        foreach (var c in downloadName)
        {
            if (c is '\r' or '\n' or '\0')
            {
                throw new ArgumentException("Download name contains invalid control characters.", nameof(downloadName));
            }
        }

        // ASCII filename + RFC 5987 filename*
        var escaped = downloadName.Replace("\"", "'", StringComparison.Ordinal);
        return $"attachment; filename=\"{escaped}\"; filename*=UTF-8''{Uri.EscapeDataString(downloadName)}";
    }

    internal static bool EtagMatches(string? ifNoneMatch, string etag)
    {
        if (string.IsNullOrWhiteSpace(ifNoneMatch))
        {
            return false;
        }

        if (ifNoneMatch.Trim() == "*")
        {
            return true;
        }

        var target = NormalizeEtag(etag);
        foreach (var part in ifNoneMatch.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            if (string.Equals(NormalizeEtag(part), target, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    private static string NormalizeEtag(string value)
    {
        value = value.Trim();
        if (value.StartsWith("W/", StringComparison.OrdinalIgnoreCase))
        {
            value = value[2..].Trim();
        }

        return value;
    }
}

/// <summary>Default problem-detail titles for HTTP status codes (RFC 9110 reason phrases).</summary>
internal static class ElsieProblemTitles
{
    public static string Get(int statusCode) => statusCode switch
    {
        400 => "Bad Request",
        401 => "Unauthorized",
        402 => "Payment Required",
        403 => "Forbidden",
        404 => "Not Found",
        405 => "Method Not Allowed",
        406 => "Not Acceptable",
        407 => "Proxy Authentication Required",
        408 => "Request Timeout",
        409 => "Conflict",
        410 => "Gone",
        411 => "Length Required",
        412 => "Precondition Failed",
        413 => "Payload Too Large",
        414 => "URI Too Long",
        415 => "Unsupported Media Type",
        416 => "Range Not Satisfiable",
        417 => "Expectation Failed",
        421 => "Misdirected Request",
        422 => "Unprocessable Content",
        426 => "Upgrade Required",
        428 => "Precondition Required",
        429 => "Too Many Requests",
        431 => "Request Header Fields Too Large",
        500 => "Internal Server Error",
        501 => "Not Implemented",
        502 => "Bad Gateway",
        503 => "Service Unavailable",
        504 => "Gateway Timeout",
        505 => "HTTP Version Not Supported",
        _ => "Unknown Status"
    };
}

/// <summary>
/// Shared framework JSON defaults for Elsie.
/// Immutable fallback — do not mutate. App configuration goes on <see cref="ElsieOptions.JsonSerializerOptions"/>
/// and is used by <see cref="ElsieContext.Json{T}"/> / binding. Static <see cref="ElsieResult.Json{T}"/> uses these defaults.
/// </summary>
public static class ElsieJson
{
    private static readonly JsonSerializerOptions s_defaultOptions = new(JsonSerializerDefaults.Web);

    /// <summary>Framework default JSON options. Treat as immutable.</summary>
    public static JsonSerializerOptions DefaultOptions => s_defaultOptions;
}
