using System.Text;

namespace Elsie;

/// <summary>
/// Host-agnostic HTTP request facade.
/// Multi-value query/headers are the source of truth; <see cref="Query"/> / <see cref="Headers"/> are first-wins views.
/// </summary>
public sealed class ElsieRequest
{
    private static readonly IReadOnlyDictionary<string, IReadOnlyList<string>> EmptyValues =
        new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase);

    private static readonly IReadOnlyDictionary<string, string> EmptyMap =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

    private static readonly IReadOnlyList<string> NoValues = Array.Empty<string>();

    private readonly IReadOnlyDictionary<string, IReadOnlyList<string>> _queryValues;
    private readonly IReadOnlyDictionary<string, IReadOnlyList<string>> _headerValues;
    private readonly string? _queryStringRaw;
    private LazyExtras? _extras;

    private sealed class LazyExtras
    {
        public IReadOnlyDictionary<string, string>? QueryView;
        public IReadOnlyDictionary<string, string>? HeadersView;
        public IDictionary<object, object?>? Items;
        public string? QueryString;
        public byte[]? BufferedBody;
    }

    /// <summary>Initializes a new instance of the ElsieRequest class.</summary>
    public ElsieRequest(
        string method,
        string path,
        IReadOnlyDictionary<string, string>? query = null,
        IReadOnlyDictionary<string, string>? headers = null,
        Stream? body = null,
        long? contentLength = null,
        string? contentType = null,
        IServiceProvider? requestServices = null,
        CancellationToken requestAborted = default,
        IDictionary<object, object?>? items = null,
        IReadOnlyDictionary<string, IReadOnlyList<string>>? queryValues = null,
        IReadOnlyDictionary<string, IReadOnlyList<string>>? headerValues = null,
        string? scheme = null,
        string? host = null,
        string? pathBase = null,
        string? protocol = null,
        string? remoteIp = null,
        string? queryString = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(method);
        Method = NormalizeMethod(method);
        Path = NormalizePath(path);
        _queryValues = queryValues ?? Promote(query);
        _headerValues = headerValues ?? Promote(headers);
        _extras = items is null ? null : new LazyExtras { Items = items };
        _queryStringRaw = queryString;
        Body = body ?? Stream.Null;
        ContentLength = contentLength;
        ContentType = contentType;
        RequestServices = requestServices ?? EmptyServiceProvider.Instance;
        RequestAborted = requestAborted;
        Scheme = scheme;
        Host = host;
        PathBase = pathBase;
        Protocol = protocol;
        RemoteIp = remoteIp;
    }

    /// <summary>Gets the method.</summary>
    public string Method { get; }
    /// <summary>Gets the path.</summary>
    public string Path { get; }

    /// <summary>
    /// Matched route template (for example <c>/users/{id}</c>), or null when no route matched.
    /// Hosts use this low-cardinality value for spans, metrics and logs instead of the raw path.
    /// </summary>
    public string? RouteTemplate { get; internal set; }

    /// <summary>URI scheme (<c>http</c>/<c>https</c>), host-filled when available.</summary>
    public string? Scheme { get; }

    /// <summary>Host header / authority, host-filled when available.</summary>
    public string? Host { get; }

    /// <summary>Path base prefix stripped before routing, host-filled when available.</summary>
    public string? PathBase { get; }

    /// <summary>HTTP protocol string (e.g. <c>HTTP/1.1</c>), host-filled when available.</summary>
    public string? Protocol { get; }

    /// <summary>Remote client IP when the host provides it.</summary>
    public string? RemoteIp { get; }

    /// <summary>Raw query string including leading <c>?</c>, or empty.</summary>
    public string QueryString
    {
        get
        {
            if (_queryStringRaw is not null)
            {
                return _queryStringRaw;
            }

            var extras = _extras ??= new LazyExtras();
            return extras.QueryString ??= BuildQueryString(_queryValues);
        }
    }

    /// <summary>First value per key. Prefer <see cref="GetQueryValues"/> for multi-value.</summary>
    public IReadOnlyDictionary<string, string> Query
    {
        get
        {
            var extras = _extras ??= new LazyExtras();
            return extras.QueryView ??= FirstWins(_queryValues);
        }
    }

    /// <summary>First value per key. Prefer <see cref="GetHeaderValues"/> for multi-value.</summary>
    public IReadOnlyDictionary<string, string> Headers
    {
        get
        {
            var extras = _extras ??= new LazyExtras();
            return extras.HeadersView ??= FirstWins(_headerValues);
        }
    }
    /// <summary>Gets or sets the body.</summary>
    public Stream Body { get; private set; }

    /// <summary>
    /// The request body's declared <c>Content-Length</c> as sent on the wire. When request-body
    /// decompression middleware (<c>Elsie.Core/RequestDecompression</c>) decodes the body, this
    /// value is intentionally NOT rewritten: it continues to reflect the wire (compressed)
    /// size, matching the header the client sent. The decoded body length is not computed (the
    /// decoded stream is served lazily, never fully buffered), so callers must not assume this
    /// equals the number of bytes read from <see cref="Body"/> after decompression.
    /// </summary>
    public long? ContentLength { get; }
    /// <summary>Gets the content type.</summary>
    public string? ContentType { get; }
    /// <summary>Gets the request services.</summary>
    public IServiceProvider RequestServices { get; }
    /// <summary>Gets the request aborted.</summary>
    public CancellationToken RequestAborted { get; }

    /// <summary>Per-request correlation id (host sets from X-Request-Id or generates).</summary>
    public string? TraceIdentifier { get; set; }

    /// <summary>
    /// Per-request bag for host adapters and middleware (auth principal, features, etc.).
    /// </summary>
    public IDictionary<object, object?> Items
    {
        get
        {
            var extras = _extras ??= new LazyExtras();
            return extras.Items ??= new Dictionary<object, object?>();
        }
    }

    /// <summary>
    /// Replace the request body stream. Body-processing middleware (e.g. request decompression)
    /// uses this to wrap the underlying stream so downstream handlers see a decoded body.
    /// The original stream is not disposed here; the caller owns both streams' lifetimes.
    /// </summary>
    public void ReplaceBody(Stream body)
    {
        ArgumentNullException.ThrowIfNull(body);
        if (ReferenceEquals(body, Body))
        {
            return;
        }

        Body = body;
        if (_extras is not null)
        {
            _extras.BufferedBody = null; // cached bytes belong to the previous stream
        }
    }

    /// <summary>Gets header.</summary>
    public string? GetHeader(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        if (_headerValues is IElsieHeaderSource source)
        {
            return source.TryGetFirst(name, out var value) ? value : null;
        }

        return _headerValues.TryGetValue(name, out var values) && values.Count > 0
            ? values[0]
            : null;
    }

    /// <summary>Gets query.</summary>
    public string? GetQuery(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        return _queryValues.TryGetValue(name, out var values) && values.Count > 0
            ? values[0]
            : null;
    }

    /// <summary>All values for a query key (empty when absent).</summary>
    public IReadOnlyList<string> GetQueryValues(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        return _queryValues.TryGetValue(name, out var values) ? values : NoValues;
    }

    /// <summary>All values for a header key (empty when absent).</summary>
    public IReadOnlyList<string> GetHeaderValues(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        if (_headerValues is IElsieHeaderSource source)
        {
            return source.GetValues(name);
        }

        return _headerValues.TryGetValue(name, out var values) ? values : NoValues;
    }

    /// <summary>First matching cookie value from the <c>Cookie</c> header, or null.</summary>
    public string? GetCookie(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        var header = GetHeader("Cookie");
        if (string.IsNullOrEmpty(header))
        {
            return null;
        }

        foreach (var part in header.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var eq = part.IndexOf('=');
            if (eq <= 0)
            {
                continue;
            }

            var key = part[..eq].Trim();
            if (!key.Equals(name, StringComparison.Ordinal))
            {
                continue;
            }

            var raw = part[(eq + 1)..].Trim();
            // RFC 6265bis §5.4: a DQUOTE-wrapped cookie-value is unquoted.
            if (raw.Length >= 2 && raw[0] == '"' && raw[^1] == '"')
            {
                raw = raw[1..^1];
            }

            try
            {
                return Uri.UnescapeDataString(raw);
            }
            catch (UriFormatException)
            {
                return raw;
            }
        }

        return null;
    }

    /// <summary>Read the entire body as UTF-8 text.</summary>
    public async Task<string> ReadTextAsync(CancellationToken cancellationToken = default)
    {
        var bytes = await BufferBodyAsync(cancellationToken).ConfigureAwait(false);
        return Encoding.UTF8.GetString(bytes);
    }

    /// <summary>
    /// Buffer the request body into memory (once). Subsequent reads return the cached buffer.
    /// Resets <see cref="Body"/> is not possible when the original stream is non-seekable;
    /// callers should use the returned bytes.
    /// </summary>
    public async Task<byte[]> BufferBodyAsync(CancellationToken cancellationToken = default)
    {
        if (_extras?.BufferedBody is { } cached)
        {
            return cached;
        }

        if (Body is IElsieBufferedRequestBody readyBody && readyBody.TryTakeBufferedBody(out var ready))
        {
            (_extras ??= new LazyExtras()).BufferedBody = ready;
            return ready;
        }

        if (Body.CanSeek && Body.Position > 0)
        {
            Body.Position = 0;
        }

        await using var ms = new MemoryStream();
        await Body.CopyToAsync(ms, cancellationToken).ConfigureAwait(false);
        var buffered = ms.ToArray();
        (_extras ??= new LazyExtras()).BufferedBody = buffered;
        return buffered;
    }

    /// <summary>ASP.NET-style path segment prefix check (case-insensitive).</summary>
    public bool PathStartsWithSegments(string prefix)
    {
        if (string.IsNullOrEmpty(prefix) || prefix == "/")
        {
            return true;
        }

        var normalized = NormalizePath(prefix);
        if (Path.Equals(normalized, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        var needle = normalized.TrimEnd('/');
        return Path.StartsWith(needle + "/", StringComparison.OrdinalIgnoreCase);
    }

    internal static string NormalizeMethod(string method)
    {
        foreach (var c in method)
        {
            if ((c >= 'a' && c <= 'z') || c > 127)
            {
                return method.ToUpperInvariant();
            }
        }

        return method;
    }

    /// <summary>Normalizes path.</summary>
    public static string NormalizePath(string? path)
    {
        if (string.IsNullOrEmpty(path))
        {
            return "/";
        }

        if (!path.StartsWith('/'))
        {
            path = "/" + path;
        }

        if (path.Length > 1 && path.EndsWith('/'))
        {
            path = path.TrimEnd('/');
        }

        return path;
    }

    private static string BuildQueryString(IReadOnlyDictionary<string, IReadOnlyList<string>> values)
    {
        if (values.Count == 0)
        {
            return string.Empty;
        }

        var sb = new StringBuilder();
        sb.Append('?');
        var first = true;
        foreach (var (key, list) in values)
        {
            foreach (var value in list)
            {
                if (!first)
                {
                    sb.Append('&');
                }

                first = false;
                sb.Append(Uri.EscapeDataString(key));
                sb.Append('=');
                sb.Append(Uri.EscapeDataString(value));
            }
        }

        return sb.ToString();
    }

    private static IReadOnlyDictionary<string, IReadOnlyList<string>> Promote(
        IReadOnlyDictionary<string, string>? single)
    {
        if (single is null || single.Count == 0)
        {
            return EmptyValues;
        }

        var map = new Dictionary<string, IReadOnlyList<string>>(single.Count, StringComparer.OrdinalIgnoreCase);
        foreach (var (key, value) in single)
        {
            map[key] = new[] { value };
        }

        return map;
    }

    private static IReadOnlyDictionary<string, string> FirstWins(
        IReadOnlyDictionary<string, IReadOnlyList<string>> values)
    {
        if (ReferenceEquals(values, EmptyValues) || values.Count == 0)
        {
            return EmptyMap;
        }

        var map = new Dictionary<string, string>(values.Count, StringComparer.OrdinalIgnoreCase);
        foreach (var (key, list) in values)
        {
            map[key] = list.Count > 0 ? list[0] : string.Empty;
        }

        return map;
    }

    private sealed class EmptyServiceProvider : IServiceProvider
    {
        public static readonly EmptyServiceProvider Instance = new();
        public object? GetService(Type serviceType) => null;
    }
}
