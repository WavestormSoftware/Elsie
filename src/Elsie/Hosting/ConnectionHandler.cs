using System.Diagnostics;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using Elsie.Diagnostics;
using Elsie.Web.Http;
using Elsie.Web.Http2;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Elsie.Web.Hosting;

internal sealed class ConnectionHandler
{
    private readonly IServiceProvider _services;
    private readonly ElsieDispatcher _dispatcher;
    private readonly ElsieServerFeatures _features;
    private readonly ElsieListenOptions _listen;
    private readonly ElsieServerOptions _serverOptions;
    private readonly Action<string>? _log;
    private readonly ILogger _logger;
    private readonly ILoggerFactory _loggerFactory;
    private readonly ElsieConsoleOutput? _console;
    private readonly HostDispatch _dispatch;

    public ConnectionHandler(
        IServiceProvider services,
        ElsieDispatcher dispatcher,
        ElsieServerFeatures features,
        ElsieListenOptions listen,
        ElsieServerOptions serverOptions,
        Action<string>? log,
        ILogger? logger = null,
        ILoggerFactory? loggerFactory = null,
        ElsieConsoleOutput? console = null)
    {
        _services = services;
        _dispatcher = dispatcher;
        _features = features;
        _listen = listen;
        _serverOptions = serverOptions ?? new ElsieServerOptions();
        _log = log;
        _loggerFactory = loggerFactory ?? NullLoggerFactory.Instance;
        _logger = logger ?? _loggerFactory.CreateLogger("Elsie.Connection");
        _console = console;
        _dispatch = new HostDispatch(services, dispatcher, features, _serverOptions, _loggerFactory, console);
    }

    public async Task RunAsync(Socket socket, CancellationToken cancellationToken)
    {
        await using var network = new NetworkStream(socket, ownsSocket: true);
        Stream stream = network;

        try
        {
            if (_listen.UseHttps)
            {
                if (_listen.Certificate is null)
                {
                    throw new InvalidOperationException("HTTPS listen requires a certificate.");
                }

                var ssl = new SslStream(network, leaveInnerStreamOpen: false);
                var sslOptions = new SslServerAuthenticationOptions
                {
                    ServerCertificate = _listen.Certificate,
                    EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13,
                    ApplicationProtocols = BuildAlpn()
                };
                if (_serverOptions.RequestHeadersTimeout > TimeSpan.Zero)
                {
                    using var handshakeCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                    handshakeCts.CancelAfter(_serverOptions.RequestHeadersTimeout);
                    await ssl.AuthenticateAsServerAsync(sslOptions, handshakeCts.Token).ConfigureAwait(false);
                }
                else
                {
                    await ssl.AuthenticateAsServerAsync(sslOptions, cancellationToken).ConfigureAwait(false);
                }

                stream = ssl;

                if (ssl.NegotiatedApplicationProtocol.Equals(SslApplicationProtocol.Http2))
                {
                    var h2 = new Http2Connection(
                        stream,
                        _services,
                        _dispatcher,
                        _features,
                        _listen,
                        _serverOptions,
                        _log,
                        socket.RemoteEndPoint,
                        _loggerFactory,
                        _console);
                    await h2.RunAsync(cancellationToken).ConfigureAwait(false);
                    return;
                }
            }

            await RunHttp1Async(stream, socket, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (OperationCanceledException)
        {
            // TLS handshake timeout or per-connection cancellation: drop quietly.
        }
        catch (IOException)
        {
        }
        catch (Exception ex)
        {
            _log?.Invoke($"Connection error: {ex.Message}");
        }
        finally
        {
            try
            {
                await stream.DisposeAsync().ConfigureAwait(false);
            }
            catch
            {
                // ignore
            }
        }
    }

    private List<SslApplicationProtocol>? BuildAlpn()
    {
        var list = new List<SslApplicationProtocol>();
        if (_listen.Protocols.HasFlag(ElsieHttpProtocols.Http2))
        {
            list.Add(SslApplicationProtocol.Http2);
        }

        if (_listen.Protocols.HasFlag(ElsieHttpProtocols.Http1))
        {
            list.Add(SslApplicationProtocol.Http11);
        }

        return list.Count == 0 ? null : list;
    }

    private async Task RunHttp1Async(Stream stream, Socket socket, CancellationToken cancellationToken)
    {
        var remote = socket.RemoteEndPoint;
        var remoteIp = ElsieRequestFactory.RemoteIpFromEndPoint(remote);
        var reader = new Http1RequestReader(
            stream,
            _serverOptions.MaxRequestLineLength,
            _serverOptions.MaxHeaderBytes,
            _serverOptions.MaxRequestBodyBytes,
            send100Continue: !_serverOptions.DisableContinue,
            requestBodyIdleTimeout: _serverOptions.RequestBodyIdleTimeout);
        try
        {
            var firstRequest = true;
            var requestCount = 0;
            var keepAliveMaxRequests = _serverOptions.KeepAliveMaxRequests;
            using var disconnectWatcher = _serverOptions.AbortRequestsOnClientDisconnect
                ? new DisconnectWatcher(socket, cancellationToken)
                : null;
            using var watchdog = new ConnectionWatchdog(disconnectWatcher, cancellationToken);
            while (!cancellationToken.IsCancellationRequested)
            {
                ParsedHttpRequest? parsed;
                var headerTimeout = firstRequest
                    ? _serverOptions.RequestHeadersTimeout
                    : _serverOptions.ConnectionIdleTimeout > TimeSpan.Zero
                        ? _serverOptions.ConnectionIdleTimeout
                        : _serverOptions.RequestHeadersTimeout;
                watchdog.BeginHeaderWait(headerTimeout);
                try
                {
                    while (true)
                    {
                        if (reader.TryReadBuffered(out parsed))
                        {
                            if (reader.ConsumeContinuePending())
                            {
                                await stream.WriteAsync("HTTP/1.1 100 Continue\r\n\r\n"u8.ToArray(), watchdog.HeaderToken)
                                    .ConfigureAwait(false);
                                await stream.FlushAsync(watchdog.HeaderToken).ConfigureAwait(false);
                            }

                            break;
                        }

                        var readTask = stream.ReadAsync(reader.FillDestination(), watchdog.HeaderToken);
                        int read;
                        if (readTask.IsCompletedSuccessfully)
                        {
                            read = readTask.Result;
                            reader.CompleteFill(read);
                        }
                        else
                        {
                            read = await readTask.ConfigureAwait(false);
                            reader.CompleteFill(read);
                        }

                        if (read == 0)
                        {
                            if (!reader.HasPartialRequest)
                            {
                                parsed = null;
                                break;
                            }

                            throw new InvalidOperationException("Unexpected EOF in headers.");
                        }
                    }
                }
                catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
                {
                    // Keep-alive idle close: no request started — drop quietly.
                    if (!firstRequest && _serverOptions.ConnectionIdleTimeout > TimeSpan.Zero)
                    {
                        return;
                    }

                    await WriteErrorAsync(stream, 408, "Request Timeout", "Header read timed out.", keepAlive: false, cancellationToken)
                        .ConfigureAwait(false);
                    return;
                }
                catch (ElsieExpectationFailedException ex)
                {
                    await WriteErrorAsync(stream, 417, "Expectation Failed", ex.Message, keepAlive: false, cancellationToken)
                        .ConfigureAwait(false);
                    return;
                }
                catch (InvalidOperationException ex)
                {
                    var timedOut = ex.Message.Contains("timed out", StringComparison.OrdinalIgnoreCase);
                    var tooLarge = ex.Message.Contains("too large", StringComparison.OrdinalIgnoreCase);
                    var headersTooLarge = tooLarge && ex.Message.Contains("header", StringComparison.OrdinalIgnoreCase);
                    var status = timedOut ? 408 : headersTooLarge ? 431 : tooLarge ? 413 : 400;
                    var title = status switch
                    {
                        408 => "Request Timeout",
                        413 => "Payload Too Large",
                        431 => "Request Header Fields Too Large",
                        _ => "Bad Request"
                    };
                    await WriteErrorAsync(stream, status, title, ex.Message, keepAlive: false, cancellationToken)
                        .ConfigureAwait(false);
                    return;
                }
                finally
                {
                    watchdog.EndHeaderWait();
                }

                if (parsed is null)
                {
                    return;
                }

                firstRequest = false;
                ElsieHttpResponse response;
                // Keep the watcher alive through dispatch and response writing too: streaming
                // responses (SSE) run their handler during write and must observe disconnects.
                watchdog.BeginRequest();
                var requestAborted = disconnectWatcher?.Token ?? cancellationToken;
                try
                {
                    await using (var scope = _services.CreateAsyncScope())
                    {
                        ElsieRequest request;
                        try
                        {
                            request = ElsieRequestFactory.Create(
                                method: parsed.Method,
                                path: parsed.Path,
                                queryString: parsed.QueryString,
                                queryValues: parsed.QueryValues,
                                headerValues: parsed.Headers,
                                body: parsed.Body,
                                contentLength: parsed.ContentLength,
                                contentType: parsed.ContentType,
                                requestServices: scope.ServiceProvider,
                                requestAborted: requestAborted,
                                scheme: _listen.UseHttps ? "https" : "http",
                                host: FirstHeader(parsed.Headers, "Host"),
                                protocol: parsed.Protocol,
                                remoteIp: remoteIp,
                                useForwardedHeaders: _serverOptions.UseForwardedHeaders);
                        }
                        catch (InvalidOperationException ex)
                        {
                            if (_services.GetService<ElsieOptions>()?.IsDevErrorPageEnabled == true)
                            {
                                var headers = new List<KeyValuePair<string, string>>();
                                foreach (var (name, values) in parsed.Headers)
                                {
                                    headers.Add(new KeyValuePair<string, string>(name, string.Join(", ", values)));
                                }

                                var requestId = FirstHeader(parsed.Headers, "X-Request-Id")
                                    ?? FirstHeader(parsed.Headers, "X-Correlation-Id")
                                    ?? Guid.NewGuid().ToString("N");
                                var devContext = new ElsieDevErrorContext
                                {
                                    Exception = ex,
                                    Method = parsed.Method,
                                    Path = parsed.Path,
                                    QueryString = parsed.QueryString,
                                    Scheme = _listen.UseHttps ? "https" : "http",
                                    Host = FirstHeader(parsed.Headers, "Host"),
                                    Protocol = parsed.Protocol,
                                    RemoteIp = remoteIp,
                                    RequestId = requestId,
                                    Headers = headers,
                                    Routed = false
                                };
                                var devResult = ElsieDevErrorPageRenderer.ToResult(
                                    devContext,
                                    400,
                                    _services.GetService<ElsieOptions>()!.DevErrorPage);
                                await Http1ResponseWriter.WriteAsync(
                                        stream,
                                        HostDispatch.FromResult(devResult),
                                        parsed.Protocol,
                                        keepAlive: false,
                                        headRequest: false,
                                        cancellationToken)
                                    .ConfigureAwait(false);
                                return;
                            }

                            await WriteErrorAsync(stream, 400, "Bad Request", ex.Message, keepAlive: false, cancellationToken)
                                .ConfigureAwait(false);
                            return;
                        }

                        try
                        {
                            response = await _dispatch.ProcessAsync(request, requestAborted).ConfigureAwait(false);
                        }
                        catch (OperationCanceledException) when (
                            requestAborted.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
                        {
                            // DisconnectWatcher fired on a genuine socket error (RST / reset) — the
                            // client is gone and there is no one to write to. Close without a response.
                            return;
                        }
                    }

                    if (response.WebSocketHandler is not null)
                    {
                        if (!WebSocketUpgrade.IsUpgradeRequest(parsed))
                        {
                            await WriteErrorAsync(
                                    stream,
                                    400,
                                    "Bad Request",
                                    "WebSocket upgrade headers required.",
                                    keepAlive: false,
                                    cancellationToken)
                                .ConfigureAwait(false);
                            return;
                        }

                        var origin = FirstHeader(parsed.Headers, "Origin");
                        if (!_serverOptions.WebSocket.IsOriginAllowed(origin))
                        {
                            await WriteErrorAsync(stream, 403, "Forbidden", "WebSocket origin is not allowed.", false, cancellationToken)
                                .ConfigureAwait(false);
                            return;
                        }

                        var key = FirstHeader(parsed.Headers, "Sec-WebSocket-Key");
                        if (string.IsNullOrEmpty(key))
                        {
                            await WriteErrorAsync(stream, 400, "Bad Request", "Missing Sec-WebSocket-Key.", false, cancellationToken)
                                .ConfigureAwait(false);
                            return;
                        }

                        var subprotocol = WebSocketUpgrade.SelectSubprotocol(
                            parsed.Headers,
                            response.WebSocketSubprotocols);
                        await WebSocketUpgrade.WriteHandshakeAsync(stream, parsed.Protocol, key!, requestAborted, subprotocol)
                            .ConfigureAwait(false);

                        ElsieMetrics.WebSocketConnections.Add(1);
                        await using var ws = new ElsieWebSocket(
                            stream,
                            leaveOpen: true,
                            options: _serverOptions.WebSocket,
                            subprotocol: subprotocol);
                        try
                        {
                            await response.WebSocketHandler(ws, requestAborted).ConfigureAwait(false);
                        }
                        catch (Exception ex)
                        {
                            _log?.Invoke($"WebSocket error: {ex.Message}");
                        }

                        return;
                    }

                    var keepAlive = parsed.KeepAlive && response.StatusCode is not (408 or 413);

                    // Keep-alive cap: after KeepAliveMaxRequests served on this connection, close it
                    // gracefully (Connection: close) rather than keeping the socket alive forever.
                    requestCount++;
                    if (keepAlive && keepAliveMaxRequests > 0 && requestCount >= keepAliveMaxRequests)
                    {
                        keepAlive = false;
                    }

                    var isHead = HttpMethods.IsHead(parsed.Method);
                    var isSse = response.ContentType?.StartsWith(
                        "text/event-stream",
                        StringComparison.OrdinalIgnoreCase) == true;
                    var hasContentLength = response.Headers.Contains("Content-Length");
                    // Unknown-length BodyWriter → chunked (SSE always chunked + close).
                    var useChunked = response.BodyWriter is not null && !isHead && (!hasContentLength || isSse);

                    try
                    {
                        if (useChunked)
                        {
                            await Http1ResponseWriter.WriteChunkedAsync(
                                    stream,
                                    response,
                                    parsed.Protocol,
                                    keepAlive: isSse ? false : keepAlive,
                                    requestAborted)
                                .ConfigureAwait(false);
                            if (isSse)
                            {
                                keepAlive = false;
                            }
                        }
                        else
                        {
                            await Http1ResponseWriter.WriteAsync(
                                    stream,
                                    response,
                                    parsed.Protocol,
                                    keepAlive,
                                    isHead,
                                    requestAborted)
                                .ConfigureAwait(false);
                        }
                    }
                    catch (OperationCanceledException) when (
                        requestAborted.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
                    {
                        // Client disconnected while the response was streaming — close quietly.
                        return;
                    }

                    // Keep-alive requires a fully framed request body on the wire.
                    if (keepAlive &&
                        parsed.Body is IDrainableRequestBody drainable &&
                        !drainable.IsFullyConsumed)
                    {
                        try
                        {
                            using var drainCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                            if (_serverOptions.RequestBodyIdleTimeout > TimeSpan.Zero)
                            {
                                drainCts.CancelAfter(_serverOptions.RequestBodyIdleTimeout);
                            }

                            await drainable.DrainAsync(drainCts.Token).ConfigureAwait(false);
                        }
                        catch
                        {
                            keepAlive = false;
                        }
                    }

                    if (!keepAlive)
                    {
                        return;
                    }
                }
                finally
                {
                    watchdog.EndRequest();
                    try
                    {
                        await parsed.Body.DisposeAsync().ConfigureAwait(false);
                    }
                    catch
                    {
                        // Body cleanup must never mask the response.
                    }
                }
            }
        }
        finally
        {
            reader.DisposeBuffer();
        }
    }

    private static string? FirstHeader(ParsedHeaderCollection headers, string name) =>
        headers.TryGetFirst(name, out var value) ? value : null;

    private static async Task WriteErrorAsync(
        Stream stream,
        int status,
        string title,
        string message,
        bool keepAlive,
        CancellationToken cancellationToken)
    {
        var response = HostDispatch.FromResult(ElsieResult.Problem(status, title, message));
        await Http1ResponseWriter.WriteAsync(stream, response, "HTTP/1.1", keepAlive, headRequest: false, cancellationToken)
            .ConfigureAwait(false);
    }
}
