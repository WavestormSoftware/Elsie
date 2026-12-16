using System.Globalization;
using System.Text;
using System.Text.Json;
using Elsie.Binding;
using Elsie.Routing;
using Microsoft.Extensions.DependencyInjection;
// MultipartFormParser is internal in Binding

namespace Elsie;

/// <summary>
/// Per-request facade available to Elsie route handlers (host-agnostic).
/// </summary>
public sealed class ElsieContext
{
    private readonly Settings _settings;

    internal sealed class Settings
    {
        public Settings(
            JsonSerializerOptions jsonSerializerOptions,
            RouteTable? routes,
            long maxBindBodySize,
            long maxFormFileBytes,
            int maxFormFiles,
            long multipartMemoryThresholdBytes,
            bool automaticContentNegotiation = true)
        {
            JsonSerializerOptions = jsonSerializerOptions;
            AutomaticContentNegotiation = automaticContentNegotiation;
            Routes = routes;
            MaxBindBodySize = maxBindBodySize > 0 ? maxBindBodySize : 4 * 1024 * 1024;
            MaxFormFileBytes = maxFormFileBytes > 0 ? maxFormFileBytes : 20 * 1024 * 1024;
            MaxFormFiles = maxFormFiles > 0 ? maxFormFiles : 20;
            MultipartMemoryThresholdBytes = multipartMemoryThresholdBytes > 0
                ? multipartMemoryThresholdBytes
                : 1L * 1024 * 1024;
        }

        public JsonSerializerOptions JsonSerializerOptions { get; }
        public RouteTable? Routes { get; }
        public long MaxBindBodySize { get; }
        public long MaxFormFileBytes { get; }
        public int MaxFormFiles { get; }
        public long MultipartMemoryThresholdBytes { get; }
        public bool AutomaticContentNegotiation { get; }
    }

    internal bool AutomaticContentNegotiation => _settings.AutomaticContentNegotiation;

    /// <summary>Initializes a new instance of the ElsieContext class.</summary>
    public ElsieContext(
        ElsieRequest request,
        ElsieResponse response,
        IReadOnlyDictionary<string, string> routeValues,
        JsonSerializerOptions? jsonSerializerOptions = null,
        RouteTable? routes = null,
        long maxBindBodySize = 4 * 1024 * 1024,
        long maxFormFileBytes = 20 * 1024 * 1024,
        int maxFormFiles = 20,
        long multipartMemoryThresholdBytes = 1L * 1024 * 1024)
        : this(
            request,
            response,
            routeValues,
            new Settings(
                jsonSerializerOptions ?? ElsieJson.DefaultOptions,
                routes,
                maxBindBodySize,
                maxFormFileBytes,
                maxFormFiles,
                multipartMemoryThresholdBytes))
    {
    }

    internal ElsieContext(
        ElsieRequest request,
        ElsieResponse response,
        IReadOnlyDictionary<string, string> routeValues,
        Settings settings)
    {
        Request = request ?? throw new ArgumentNullException(nameof(request));
        Response = response ?? throw new ArgumentNullException(nameof(response));
        RouteValues = routeValues ?? throw new ArgumentNullException(nameof(routeValues));
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
    }

    /// <summary>Gets the request.</summary>
    public ElsieRequest Request { get; }
    /// <summary>Gets the response.</summary>
    public ElsieResponse Response { get; }

    /// <summary>
    /// Route values for the matched route. The dispatcher populates them right after route
    /// lookup (before the middleware pipeline runs) so middleware can bind route parameters.
    /// </summary>
    public IReadOnlyDictionary<string, string> RouteValues { get; internal set; }

    /// <summary>
    /// Pipeline outcome. Middleware and handlers set this to produce a response. When the full
    /// pipeline completes with a null result the request is treated as not handled (404).
    /// </summary>
    public ElsieResult? Result { get; set; }

    /// <summary>
    /// The matched endpoint descriptor, populated before the pipeline runs (null when the request
    /// matched no route). Middleware uses it to read endpoint metadata and conventions.
    /// </summary>
    public RouteDescriptor? Endpoint { get; internal set; }

    /// <summary>
    /// Cancellation token the dispatcher uses for this request (linked from the caller's token
    /// and <see cref="RequestAborted"/>). Middleware adapters that need the dispatch-wide token
    /// (e.g. before-hook gates) observe this instead of the transport-only aborted token.
    /// </summary>
    internal CancellationToken DispatchCancellationToken { get; set; } = CancellationToken.None;

    /// <summary>Gets the request services.</summary>
    public IServiceProvider RequestServices => Request.RequestServices;

    /// <summary>Alias for <see cref="RequestServices"/>.</summary>
    public IServiceProvider Services => Request.RequestServices;

    /// <summary>Gets the request aborted.</summary>
    public CancellationToken RequestAborted => Request.RequestAborted;

    /// <summary>JSON options for this request (from <see cref="ElsieOptions"/>).</summary>
    public JsonSerializerOptions JsonSerializerOptions => _settings.JsonSerializerOptions;

    /// <summary>Resolve a required service from the current request scope.</summary>
    public T GetRequiredService<T>() where T : notnull =>
        RequestServices.GetRequiredService<T>();

    /// <summary>Resolve an optional service from the current request scope.</summary>
    public T? GetService<T>() => RequestServices.GetService<T>();

    /// <summary>Route or default.</summary>
    public string? RouteOrDefault(string key) =>
        RouteValues.TryGetValue(key, out var value) ? value : null;

    /// <summary>Query or default.</summary>
    public string? QueryOrDefault(string key) => Request.GetQuery(key);

    /// <summary>Route&lt;t&gt;.</summary>
    public T? Route<T>(string key)
    {
        TryRoute(key, out T? value);
        return value;
    }

    /// <summary>Query&lt;t&gt;.</summary>
    public T? Query<T>(string key)
    {
        TryQuery(key, out T? value);
        return value;
    }

    /// <summary>Tries to route&lt;t&gt;.</summary>
    public bool TryRoute<T>(string key, out T? value)
    {
        value = default;
        if (!RouteValues.TryGetValue(key, out var raw))
        {
            return false;
        }

        if (!ElsieValueConverters.TryConvert(typeof(T), raw, out var converted, out _))
        {
            return false;
        }

        value = converted is null ? default : (T)converted;
        return true;
    }

    /// <summary>Tries to query&lt;t&gt;.</summary>
    public bool TryQuery<T>(string key, out T? value)
    {
        value = default;
        var raw = Request.GetQuery(key);
        if (raw is null)
        {
            return false;
        }

        if (!ElsieValueConverters.TryConvert(typeof(T), raw, out var converted, out _))
        {
            return false;
        }

        value = converted is null ? default : (T)converted;
        return true;
    }

    /// <summary>Requires route&lt;t&gt;.</summary>
    public bool RequireRoute<T>(string key, out T? value, out ElsieResult? error)
    {
        if (TryRoute(key, out value))
        {
            error = null;
            return true;
        }

        value = default;
        error = ElsieResult.BadRequest($"Route value '{key}' must be a valid {typeof(T).Name}.");
        return false;
    }

    /// <summary>Requires query&lt;t&gt;.</summary>
    public bool RequireQuery<T>(string key, out T? value, out ElsieResult? error)
    {
        if (TryQuery(key, out value))
        {
            error = null;
            return true;
        }

        value = default;
        error = ElsieResult.BadRequest($"Query value '{key}' must be a valid {typeof(T).Name}.");
        return false;
    }

    /// <summary>Bind a POCO from route values (property name = route key, case-insensitive).</summary>
    public ElsieBindResult<T> BindRoute<T>() where T : new()
    {
        var map = new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var (k, v) in RouteValues)
        {
            map[k] = new[] { v };
        }

        return ElsieObjectBinder.Bind<T>(map);
    }

    /// <summary>Bind a POCO from query string (supports repeated keys → arrays/lists).</summary>
    public ElsieBindResult<T> BindQuery<T>() where T : new()
    {
        var map = new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var key in Request.Query.Keys)
        {
            map[key] = Request.GetQueryValues(key);
        }

        return ElsieObjectBinder.Bind<T>(map);
    }

    /// <summary>
    /// Bind <c>application/x-www-form-urlencoded</c> or <c>multipart/form-data</c> into <typeparamref name="T"/>.
    /// Multipart file parts are ignored for POCO binding (field values only).
    /// </summary>
    public async Task<ElsieBindResult<T>> BindFormAsync<T>(CancellationToken cancellationToken = default)
        where T : new()
    {
        var contentType = Request.ContentType ?? string.Empty;
        if (contentType.Length > 0
            && contentType.Contains("multipart/", StringComparison.OrdinalIgnoreCase))
        {
            return await BindMultipartFormAsync<T>(cancellationToken).ConfigureAwait(false);
        }

        if (contentType.Length > 0
            && !contentType.Contains("application/x-www-form-urlencoded", StringComparison.OrdinalIgnoreCase))
        {
            return ElsieBindResult<T>.Fail(ElsieResult.BadRequest(
                "Expected Content-Type application/x-www-form-urlencoded or multipart/form-data."));
        }

        byte[] bytes;
        try
        {
            bytes = await ReadBodyWithLimitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (InvalidOperationException ex)
        {
            return ElsieBindResult<T>.Fail(MapFormError(ex));
        }

        var text = Encoding.UTF8.GetString(bytes);
        var map = ParseFormUrlEncodedMulti(text);
        return ElsieObjectBinder.Bind<T>(map);
    }

    private async Task<ElsieBindResult<T>> BindMultipartFormAsync<T>(CancellationToken cancellationToken)
        where T : new()
    {
        byte[] bytes;
        try
        {
            bytes = await ReadBodyWithLimitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (InvalidOperationException ex)
        {
            return ElsieBindResult<T>.Fail(MapFormError(ex));
        }

        try
        {
            var map = MultipartFormParser.ParseFields(bytes, Request.ContentType ?? string.Empty);
            return ElsieObjectBinder.Bind<T>(map);
        }
        catch (InvalidOperationException ex)
        {
            return ElsieBindResult<T>.Fail(MapFormError(ex));
        }
    }

    /// <summary>
    /// Build a path for a named route. Values may be a dictionary or an anonymous object.
    /// When <paramref name="absolute"/> is true, prefixes scheme://host and path base when available.
    /// </summary>
    public string UrlFor(string name, object? values = null, bool absolute = false)
    {
        if (_settings.Routes is null)
        {
            throw new InvalidOperationException(
                "Link generation requires a RouteTable on the context (normal dispatcher path).");
        }

        var path = _settings.Routes.GetPathByName(name, values);
        if (!absolute)
        {
            return path;
        }

        var scheme = Request.Scheme ?? "http";
        var host = Request.Host;
        if (string.IsNullOrWhiteSpace(host))
        {
            return path;
        }

        var pathBase = Request.PathBase ?? string.Empty;
        if (pathBase.Length > 0 && pathBase.EndsWith('/'))
        {
            pathBase = pathBase.TrimEnd('/');
        }

        return $"{scheme}://{host}{pathBase}{path}";
    }

    /// <summary>
    /// Parse multipart or urlencoded form including file parts. Caller should dispose the result.
    /// </summary>
    public async Task<ElsieBindResult<ElsieFormCollection>> ReadFormAsync(CancellationToken cancellationToken = default)
    {
        var contentType = Request.ContentType ?? string.Empty;
        var isMultipart = contentType.Contains("multipart/", StringComparison.OrdinalIgnoreCase);
        var isUrlEncoded = contentType.Contains("application/x-www-form-urlencoded", StringComparison.OrdinalIgnoreCase);
        if (contentType.Length > 0 && !isMultipart && !isUrlEncoded)
        {
            return ElsieBindResult<ElsieFormCollection>.Fail(Problem(
                415,
                "Unsupported Media Type",
                "Expected Content-Type application/x-www-form-urlencoded or multipart/form-data."));
        }

        if (isMultipart)
        {
            try
            {
                if (Request.ContentLength is { } declared && declared > _settings.MaxBindBodySize)
                {
                    throw new MultipartFormException(
                        $"Body exceeds max size of {_settings.MaxBindBodySize} bytes.", tooLarge: true);
                }

                // Stream parse: large file parts spill to temp files per MultipartMemoryThresholdBytes.
                await using var limited = new SizeLimitedStream(Request.Body, _settings.MaxBindBodySize);
                var form = await MultipartFormParser.ParseAsync(
                        limited,
                        contentType,
                        _settings.MaxFormFileBytes,
                        _settings.MaxFormFiles,
                        _settings.MultipartMemoryThresholdBytes,
                        cancellationToken)
                    .ConfigureAwait(false);
                return ElsieBindResult<ElsieFormCollection>.Success(form);
            }
            catch (InvalidOperationException ex)
            {
                return ElsieBindResult<ElsieFormCollection>.Fail(MapFormError(ex));
            }
        }

        // urlencoded: fields only
        byte[] bodyBytes;
        try
        {
            bodyBytes = await ReadBodyWithLimitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (InvalidOperationException ex)
        {
            return ElsieBindResult<ElsieFormCollection>.Fail(MapFormError(ex));
        }

        var text = Encoding.UTF8.GetString(bodyBytes);
        var multi = ParseFormUrlEncodedMulti(text);
        return ElsieBindResult<ElsieFormCollection>.Success(
            new ElsieFormCollection(multi, Array.Empty<ElsieFormFile>()));
    }

    /// <summary>Multipart files only (empty when not multipart).</summary>
    public async Task<ElsieBindResult<IReadOnlyList<ElsieFormFile>>> ReadFormFilesAsync(
        CancellationToken cancellationToken = default)
    {
        var form = await ReadFormAsync(cancellationToken).ConfigureAwait(false);
        if (!form.IsSuccess)
        {
            return ElsieBindResult<IReadOnlyList<ElsieFormFile>>.Fail(form.Error!);
        }

        return ElsieBindResult<IReadOnlyList<ElsieFormFile>>.Success(form.Value!.Files);
    }

    /// <summary>
    /// Deserialize JSON body. Returns a failed bind result (400 problem+json) when missing/invalid.
    /// Honors <see cref="ElsieOptions.MaxBindBodySize"/>.
    /// </summary>
    public async Task<ElsieBindResult<T>> BindJsonAsync<T>(CancellationToken cancellationToken = default)
    {
        try
        {
            if (!IsJsonContentType(Request.ContentType))
            {
                return ElsieBindResult<T>.Fail(ElsieResult.Problem(415, "Unsupported Media Type",
                    "Expected Content-Type application/json (or *+json)."));
            }

            if (Request.ContentLength is 0)
            {
                return ElsieBindResult<T>.Fail(ElsieResult.BadRequest("JSON body is required."));
            }

            byte[] bytes;
            try
            {
                bytes = await ReadBodyWithLimitAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (InvalidOperationException ex)
            {
                return ElsieBindResult<T>.Fail(ElsieResult.BadRequest(
                    ex.Message.Contains("max size", StringComparison.OrdinalIgnoreCase)
                        ? ex.Message.Replace("Body exceeds", "JSON body exceeds", StringComparison.Ordinal)
                        : ex.Message));
            }

            if (bytes.Length == 0)
            {
                return ElsieBindResult<T>.Fail(ElsieResult.BadRequest("JSON body is required."));
            }

            var value = JsonSerializer.Deserialize<T>(bytes, JsonSerializerOptions);

            if (value is null)
            {
                return ElsieBindResult<T>.Fail(ElsieResult.BadRequest("JSON body is required."));
            }

            return ElsieBindResult<T>.Success(value);
        }
        catch (JsonException ex)
        {
            var path = ex.Path is { Length: > 0 } p ? $" (path: {p})" : string.Empty;
            return ElsieBindResult<T>.Fail(ElsieResult.BadRequest($"Invalid JSON{path}: {ex.Message}"));
        }
    }

    /// <summary>
    /// Problem+json (RFC 9457) with <c>instance</c> = request path and optional <c>traceId</c> from
    /// Activity.Current. <c>title</c> defaults to the status reason phrase; <c>extensions</c> adds
    /// top-level extension members.
    /// </summary>
    public ElsieResult Problem(
        int statusCode,
        string? title = null,
        string? detail = null,
        IReadOnlyDictionary<string, object?>? extensions = null) =>
        ElsieResult.Problem(
            statusCode,
            title,
            detail,
            JsonSerializerOptions,
            instance: Request.Path,
            traceId: System.Diagnostics.Activity.Current?.Id,
            extensions: extensions);

    /// <summary>Serialize <paramref name="value"/> with this request's JSON options (app options).</summary>
    public ElsieResult Json<T>(T value, int statusCode = 200) =>
        ElsieResult.Json(value, statusCode, JsonSerializerOptions);

    /// <summary>
    /// Send <c>103 Early Hints</c> (RFC 9118) with the given <c>Link</c> header values before the
    /// final response. Each value is a full Link header value (e.g.
    /// <c>"&lt;/app.css&gt;; rel=preload; as=style"</c>). Repeatable; additional calls append more
    /// links. A no-op when the response has already started (the handler has produced a result) or
    /// for an upgrade/streaming response.
    /// </summary>
    public void SendEarlyHints(params string[] links)
    {
        ArgumentNullException.ThrowIfNull(links);
        if (links.Length == 0 || Result is not null)
        {
            return; // response already started (or nothing to send) — no-op
        }

        foreach (var link in links)
        {
            if (!string.IsNullOrWhiteSpace(link))
            {
                Response.AddEarlyHint(link);
            }
        }
    }


    private ElsieResult MapFormError(Exception ex)
    {
        if (ex is MultipartFormException multipart)
        {
            return multipart.TooLarge
                ? Problem(413, "Payload Too Large", multipart.Message)
                : Problem(400, "Bad Request", multipart.Message);
        }

        var tooLarge = ex.Message.Contains("exceeds max size", StringComparison.OrdinalIgnoreCase)
            || ex.Message.Contains("Too many", StringComparison.OrdinalIgnoreCase);
        return tooLarge
            ? Problem(413, "Payload Too Large", ex.Message)
            : Problem(400, "Bad Request", ex.Message);
    }

    private async Task<byte[]> ReadBodyWithLimitAsync(CancellationToken cancellationToken)
    {
        if (Request.ContentLength is { } declared && declared > _settings.MaxBindBodySize)
        {
            throw new InvalidOperationException($"Body exceeds max size of {_settings.MaxBindBodySize} bytes.");
        }

        // Cache on the request so before-hooks (e.g. antiforgery form field) and binders share one read.
        var bytes = await Request.BufferBodyAsync(cancellationToken).ConfigureAwait(false);
        if (bytes.LongLength > _settings.MaxBindBodySize)
        {
            throw new InvalidOperationException($"Body exceeds max size of {_settings.MaxBindBodySize} bytes.");
        }

        return bytes;
    }


    private static bool IsJsonContentType(string? contentType)
    {
        if (string.IsNullOrWhiteSpace(contentType))
        {
            // Many clients omit Content-Type; attempt deserialize.
            return true;
        }

        var media = contentType;
        var semi = media.IndexOf(';');
        if (semi >= 0)
        {
            media = media[..semi];
        }

        media = media.Trim();
        return media.StartsWith("application/json", StringComparison.OrdinalIgnoreCase)
            || media.EndsWith("+json", StringComparison.OrdinalIgnoreCase);
    }

    private static Dictionary<string, IReadOnlyList<string>> ParseFormUrlEncodedMulti(string text)
    {
        var map = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrEmpty(text))
        {
            return new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase);
        }

        foreach (var part in text.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            string key;
            string value;
            var eq = part.IndexOf('=');
            if (eq < 0)
            {
                key = Uri.UnescapeDataString(part.Replace('+', ' '));
                value = string.Empty;
            }
            else
            {
                key = Uri.UnescapeDataString(part[..eq].Replace('+', ' '));
                value = Uri.UnescapeDataString(part[(eq + 1)..].Replace('+', ' '));
            }

            if (!map.TryGetValue(key, out var list))
            {
                list = [];
                map[key] = list;
            }

            list.Add(value);
        }

        return map.ToDictionary(
            static kv => kv.Key,
            static kv => (IReadOnlyList<string>)kv.Value,
            StringComparer.OrdinalIgnoreCase);
    }

    private sealed class SizeLimitedStream : Stream
    {
        private readonly Stream _inner;
        private readonly long _limit;
        private long _read;

        public SizeLimitedStream(Stream inner, long limit)
        {
            _inner = inner;
            _limit = limit;
        }

        public override bool CanRead => _inner.CanRead;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position
        {
            get => _read;
            set => throw new NotSupportedException();
        }

        public override void Flush() => _inner.Flush();

        public override int Read(byte[] buffer, int offset, int count)
        {
            var n = _inner.Read(buffer, offset, count);
            Accumulate(n);
            return n;
        }

        public override async Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
        {
            var n = await _inner.ReadAsync(buffer.AsMemory(offset, count), cancellationToken).ConfigureAwait(false);
            Accumulate(n);
            return n;
        }

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            var n = await _inner.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
            Accumulate(n);
            return n;
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        private void Accumulate(int n)
        {
            if (n <= 0) return;
            _read += n;
            if (_read > _limit)
            {
                throw new InvalidOperationException($"Body exceeds max size of {_limit} bytes.");
            }
        }
    }
}
