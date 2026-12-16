namespace Elsie;

/// <summary>
/// Fully baked HTTP response for any host to write.
/// Produced by <see cref="FromDispatch"/> — single materialization path for host + in-memory.
/// </summary>
public sealed class ElsieHttpResponse
{
    private readonly ElsieResponse? _trailerSource;
    private readonly IReadOnlyList<KeyValuePair<string, string>> _trailers;

    private ElsieHttpResponse(
        int statusCode,
        string? contentType,
        ElsieHeaders headers,
        ReadOnlyMemory<byte>? body,
        Func<Stream, CancellationToken, Task>? bodyWriter,
        Func<ElsieWebSocket, CancellationToken, Task>? webSocketHandler = null,
        IReadOnlyList<KeyValuePair<string, string>>? trailers = null,
        IReadOnlyList<string>? earlyHints = null,
        IReadOnlyList<string>? webSocketSubprotocols = null,
        ElsieResponse? trailerSource = null)
    {
        StatusCode = statusCode;
        ContentType = contentType;
        Headers = headers;
        Body = body;
        BodyWriter = bodyWriter;
        WebSocketHandler = webSocketHandler;
        _trailerSource = trailerSource;
        _trailers = trailers ?? Array.Empty<KeyValuePair<string, string>>();
        EarlyHints = earlyHints ?? Array.Empty<string>();
        WebSocketSubprotocols = webSocketSubprotocols ?? Array.Empty<string>();
    }

    /// <summary>Gets the HTTP status code.</summary>
    public int StatusCode { get; }
    /// <summary>Gets the content type.</summary>
    public string? ContentType { get; }
    /// <summary>Gets the headers.</summary>
    public ElsieHeaders Headers { get; }
    /// <summary>Gets the body.</summary>
    public ReadOnlyMemory<byte>? Body { get; }
    /// <summary>Gets the body writer.</summary>
    public Func<Stream, CancellationToken, Task>? BodyWriter { get; }
    /// <summary>Gets the web socket handler.</summary>
    public Func<ElsieWebSocket, CancellationToken, Task>? WebSocketHandler { get; }

    /// <summary>Subprotocols the endpoint accepts for a WebSocket upgrade (empty when none).</summary>
    public IReadOnlyList<string> WebSocketSubprotocols { get; }

    /// <summary>Response trailers (HTTP/2 / HTTP/3 trailing HEADERS after the body).</summary>
    public IReadOnlyList<KeyValuePair<string, string>> Trailers =>
        _trailerSource is not null ? _trailerSource.Trailers : _trailers;

    /// <summary>
    /// Pending <c>103 Early Hints</c> Link values, drained by the transport writers before the
    /// final response (RFC 9118). Empty when the handler did not call <see cref="ElsieContext.SendEarlyHints"/>.
    /// </summary>
    public IReadOnlyList<string> EarlyHints { get; }

    /// <summary>Construct a response directly (host transforms, compression, static files).</summary>
    public static ElsieHttpResponse Create(
        int statusCode,
        string? contentType,
        ElsieHeaders headers,
        ReadOnlyMemory<byte>? body,
        Func<Stream, CancellationToken, Task>? bodyWriter = null,
        Func<ElsieWebSocket, CancellationToken, Task>? webSocketHandler = null,
        IReadOnlyList<KeyValuePair<string, string>>? trailers = null,
        IReadOnlyList<string>? earlyHints = null,
        IReadOnlyList<string>? webSocketSubprotocols = null) =>
        new(statusCode, contentType, headers ?? new ElsieHeaders(), body, bodyWriter, webSocketHandler, trailers, earlyHints, webSocketSubprotocols);

    /// <summary>Construct a response directly (host transforms, compression, static files).</summary>
    public static ElsieHttpResponse Create(
        int statusCode,
        string? contentType,
        ElsieHeaders headers,
        ReadOnlyMemory<byte>? body,
        Func<Stream, CancellationToken, Task>? bodyWriter = null,
        Func<ElsieWebSocket, CancellationToken, Task>? webSocketHandler = null) =>
        new(statusCode, contentType, headers ?? new ElsieHeaders(), body, bodyWriter, webSocketHandler);

    /// <summary>
    /// Materialize a dispatch outcome.
    /// Returns <c>null</c> for <see cref="ElsieDispatchStatus.NotFound"/> (host fallthrough).
    /// Header merge: hook headers → result headers → Set-Cookie from <see cref="ElsieResponse"/>.
    /// </summary>
    public static ElsieHttpResponse? FromDispatch(ElsieDispatchResult outcome)
    {
        ArgumentNullException.ThrowIfNull(outcome);

        switch (outcome.Status)
        {
            case ElsieDispatchStatus.NotFound:
                return null;

            case ElsieDispatchStatus.MethodNotAllowed:
                {
                    var headers = new ElsieHeaders();
                    headers.Set("Allow", string.Join(", ", outcome.AllowedMethods));
                    var problem = ElsieResult.Problem(
                        405,
                        title: "Method Not Allowed",
                        detail: $"Allowed: {string.Join(", ", outcome.AllowedMethods)}");
                    return new(405, problem.ContentType, headers, problem.Body, bodyWriter: null);
                }

            case ElsieDispatchStatus.NotImplemented:
                {
                    var problem = ElsieResult.Problem(
                        501,
                        title: "Not Implemented",
                        detail: "The request method is not supported by this server.");
                    return new(501, problem.ContentType, problem.Headers, problem.Body, bodyWriter: null);
                }

            case ElsieDispatchStatus.Handled:
                {
                    var result = outcome.Result!;
                    var response = outcome.Response;
                    var resultHeaders = result.HeaderBag;
                    var responseHeaders = response?.HeaderBag;
                    ElsieHeaders headers;
                    if (result.Fresh &&
                        resultHeaders is { Count: > 0 } &&
                        responseHeaders is null or { Count: 0 })
                    {
                        // The mapper owns this result for this request, so the host can adopt its
                        // bag instead of copying it into a second bag.
                        headers = resultHeaders;
                        if (response is not null && response.SetCookies.Count > 0)
                        {
                            foreach (var cookie in response.SetCookies)
                            {
                                headers.Add("Set-Cookie", cookie);
                            }
                        }
                    }
                    else
                    {
                        headers = new ElsieHeaders();
                        if (responseHeaders is { Count: > 0 })
                        {
                            headers.MergeFrom(responseHeaders);
                        }

                        if (resultHeaders is { Count: > 0 })
                        {
                            headers.MergeFrom(resultHeaders);
                        }

                        if (response is not null && response.SetCookies.Count > 0)
                        {
                            foreach (var cookie in response.SetCookies)
                            {
                                headers.Add("Set-Cookie", cookie);
                            }
                        }
                    }

                    return new(
                        result.StatusCode,
                        result.ContentType,
                        headers,
                        result.Body,
                        result.BodyWriter,
                        result.WebSocketHandler,
                        trailers: null,
                        response?.EarlyHints,
                        result.WebSocketSubprotocols,
                        trailerSource: response);
                }

            default:
                throw new InvalidOperationException($"Unknown dispatch status '{outcome.Status}'.");
        }
    }

    /// <summary>Write body to <paramref name="stream"/> (BodyWriter preferred, else Body bytes).</summary>
    public async Task WriteBodyAsync(Stream stream, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(stream);
        if (BodyWriter is not null)
        {
            await BodyWriter(stream, cancellationToken).ConfigureAwait(false);
            return;
        }

        if (Body is { Length: > 0 } memory)
        {
            await stream.WriteAsync(memory, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>Buffer body into a byte array (tests / in-memory hosts).</summary>
    public async Task<byte[]> BufferBodyAsync(CancellationToken cancellationToken = default)
    {
        if (BodyWriter is not null)
        {
            await using var ms = new MemoryStream();
            await BodyWriter(ms, cancellationToken).ConfigureAwait(false);
            return ms.ToArray();
        }

        if (Body is { } memory)
        {
            return memory.ToArray();
        }

        return Array.Empty<byte>();
    }
}
