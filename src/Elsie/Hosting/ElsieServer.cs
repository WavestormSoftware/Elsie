using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Quic;
using System.Net.Security;
using System.Net.Sockets;
using Elsie.Routing;
using Elsie.Web.Http3;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Elsie.Web.Hosting;

internal sealed class ElsieServer : IHostedService, IAsyncDisposable
{
    private readonly IServiceProvider _services;
    private readonly bool _ownsServices;
    private readonly ElsieDispatcher _dispatcher;
    private readonly ElsieServerFeatures _features;
    private readonly IReadOnlyList<ElsieListenOptions> _endpoints;
    private readonly ElsieServerOptions _serverOptions;
    private readonly Action<string>? _log;
    private readonly ILogger _logger;
    private readonly ILoggerFactory _loggerFactory;
    private readonly ElsieConsoleOutput? _console;
    private readonly bool _hasExternalLogger;
    private readonly Microsoft.Extensions.Configuration.IConfiguration? _configuration;
    private readonly List<TcpListener> _listeners = new();
    private readonly List<Socket> _unixListeners = new();
    private readonly List<string> _unixPaths = new();
#pragma warning disable CA1416 // guarded by QuicListener.IsSupported + OS checks at runtime
    private readonly List<QuicListener> _quicListeners = new();
    private readonly ConcurrentDictionary<Guid, Http3ConnectionEntry> _http3Connections = new();
#pragma warning restore CA1416
    private readonly CancellationTokenSource _cts = new();
    private readonly List<Task> _acceptLoops = new();
    private readonly ConcurrentDictionary<Guid, ConnectionEntry> _connections = new();
    private readonly SemaphoreSlim _connectionSlots;
    private int _started;

    public ElsieServer(
        IServiceProvider services,
        ElsieDispatcher dispatcher,
        ElsieServerFeatures features,
        IReadOnlyList<ElsieListenOptions> endpoints,
        ElsieServerOptions serverOptions,
        Action<string>? log,
        ILoggerFactory? loggerFactory = null,
        bool ownsServices = true,
        ElsieConsoleOutput? console = null,
        bool hasExternalLogger = false,
        Microsoft.Extensions.Configuration.IConfiguration? configuration = null)
    {
        _services = services;
        _ownsServices = ownsServices;
        _dispatcher = dispatcher;
        _features = features;
        _endpoints = endpoints;
        _serverOptions = serverOptions ?? new ElsieServerOptions();
        _log = log;
        _console = console;
        _hasExternalLogger = hasExternalLogger;
        _configuration = configuration;
        _loggerFactory = loggerFactory ?? NullLoggerFactory.Instance;
        _logger = _loggerFactory.CreateLogger("Elsie.Server");
        var max = Math.Max(1, _serverOptions.MaxConcurrentConnections);
        _connectionSlots = new SemaphoreSlim(max, max);
    }

    public IReadOnlyList<IPEndPoint> BoundEndpoints { get; private set; } = Array.Empty<IPEndPoint>();

    /// <summary>Unix domain socket paths this server is listening on.</summary>
    public IReadOnlyList<string> BoundUnixSocketPaths { get; private set; } = Array.Empty<string>();

    public async Task StartAsync(CancellationToken cancellationToken = default)
    {
        if (Interlocked.Exchange(ref _started, 1) != 0)
        {
            throw new InvalidOperationException("Server already started.");
        }

        var startedAt = Stopwatch.GetTimestamp();
        var routes = _services.GetRequiredService<Routing.RouteTable>();
        _features.WarmOpenApi(routes);

        var bound = new List<IPEndPoint>();
        var listeningUrls = new List<string>();
        foreach (var ep in _endpoints)
        {
            if (ep.IsUnixSocket)
            {
                StartUnixListener(ep, listeningUrls);
                continue;
            }

            var listener = new TcpListener(ep.Address, ep.Port);
            listener.Start(Math.Max(1, _serverOptions.ListenBacklog));
            var local = (IPEndPoint)listener.LocalEndpoint;
            bound.Add(local);
            _listeners.Add(listener);
            var scheme = ep.UseHttps ? "https" : "http";
            listeningUrls.Add($"{scheme}://{FormatHost(local)}/");
            _acceptLoops.Add(AcceptLoopAsync(listener, ep, _cts.Token));
            await StartHttp3ListenerIfSupportedAsync(ep, local.Port).ConfigureAwait(false);
        }

        BoundEndpoints = bound;
        BoundUnixSocketPaths = _unixPaths.ToArray();

        var elapsedMs = Stopwatch.GetElapsedTime(startedAt).TotalMilliseconds;
        WriteStartupBlock(routes, listeningUrls, elapsedMs);
    }

    private void WriteStartupBlock(RouteTable routes, List<string> listeningUrls, double elapsedMs)
    {
        if (!_serverOptions.Startup.Enabled)
        {
            return;
        }

        var environment = _services.GetService<ElsieOptions>()?.EnvironmentName
            ?? Environment.GetEnvironmentVariable("DOTNET_ENVIRONMENT")
            ?? Environment.GetEnvironmentVariable("ELSIE_ENVIRONMENT")
            ?? "Production";
        var plainHttp = _endpoints.Any(static ep => !ep.UseHttps);
        var lines = ElsieStartupBlock.Build(
            _serverOptions.Startup,
            environment,
            listeningUrls,
            routes.Routes,
            elapsedMs,
            plainHttp);

        if (_console is not null)
        {
            foreach (var line in lines)
            {
                _console.WriteStartupLine(line);
            }

            return;
        }

        if (_hasExternalLogger)
        {
            var startupLogger = _loggerFactory.CreateLogger("Elsie.Startup");
            var configuration = _configuration
                ?? _services.GetService<Microsoft.Extensions.Configuration.IConfiguration>();
            var minimum = ElsieConsoleOutput.ResolveMinimumLevel(configuration, _loggerFactory, "Elsie");
            foreach (var line in lines)
            {
                if (line.Level >= minimum && startupLogger.IsEnabled(line.Level))
                {
                    startupLogger.Log(line.Level, "{Message}", line.Text);
                }
            }
        }
    }

    /// <summary>
    /// Starts the HTTP/3 (QUIC) listener for <paramref name="ep"/> when enabled and the
    /// platform has QUIC support (libmsquic). Silently skipped otherwise.
    /// </summary>
    /// <param name="ep">The listen options.</param>
    /// <param name="tcpPort">The TCP listener's actual bound port, so HTTP/3 (UDP) shares the
    /// same numeric port — required for ephemeral (port 0) listens and for clients that resolve
    /// one endpoint for both transports.</param>
#pragma warning disable CA1416 // guarded by QuicListener.IsSupported + OS checks at runtime
    private async Task StartHttp3ListenerIfSupportedAsync(ElsieListenOptions ep, int tcpPort)
    {
        if (!ep.EnableHttp3 || !ep.UseHttps || ep.Certificate is null || !QuicListener.IsSupported)
        {
            return;
        }

        if (!OperatingSystem.IsLinux() && !OperatingSystem.IsWindows() && !OperatingSystem.IsMacOS())
        {
            return;
        }

        var options = new QuicListenerOptions
        {
            ListenEndPoint = new IPEndPoint(ep.Address, tcpPort),
            ApplicationProtocols = [SslApplicationProtocol.Http3],
            ConnectionOptionsCallback = (_, _, _) => ValueTask.FromResult(new QuicServerConnectionOptions
            {
                ServerAuthenticationOptions = new SslServerAuthenticationOptions
                {
                    ServerCertificate = ep.Certificate,
                    ApplicationProtocols = [SslApplicationProtocol.Http3]
                },
                MaxInboundBidirectionalStreams = _serverOptions.MaxConcurrentStreams > 0 ? _serverOptions.MaxConcurrentStreams : 100,
                MaxInboundUnidirectionalStreams = Math.Max(3, _serverOptions.Http3MaxInboundUnidirectionalStreams),
                DefaultStreamErrorCode = 0x0100, // H3_NO_ERROR
                DefaultCloseErrorCode = 0x0100  // H3_NO_ERROR
            })
        };

        QuicListener listener;
        try
        {
            listener = await QuicListener.ListenAsync(options, _cts.Token).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "HTTP/3 listener is unavailable on udp://{Host}:{Port}; continuing with TCP only.", ep.Address, tcpPort);
            return;
        }

        _quicListeners.Add(listener);
        _acceptLoops.Add(AcceptHttp3LoopAsync(listener, ep, _cts.Token));
    }

    private async Task AcceptHttp3LoopAsync(QuicListener listener, ElsieListenOptions ep, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            QuicConnection connection;
            try
            {
                connection = await listener.AcceptConnectionAsync(ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                break;
            }
            catch (ObjectDisposedException)
            {
                break;
            }
            catch (QuicException)
            {
                if (ct.IsCancellationRequested)
                {
                    break;
                }

                continue;
            }

            var conn = connection;
            var id = Guid.NewGuid();

            // Bound HTTP/3 connections by the same MaxConcurrentConnections slot as TCP: when
            // over the limit the connection is refused (no response is possible on QUIC before
            // the connection is established).
            if (!_connectionSlots.Wait(0))
            {
                ElsieMetrics.ConnectionsRejected.Add(1);
                _logger.LogWarning("Refusing HTTP/3 connection: max concurrent connections reached.");
                try { await conn.DisposeAsync().ConfigureAwait(false); } catch { /* ignore */ }
                continue;
            }

            var task = Task.Run(
                async () =>
                {
                    try
                    {
                        await RunHttp3ConnectionAsync(conn, ep, ct).ConfigureAwait(false);
                    }
                    catch (Exception ex)
                    {
                        _logger.LogError(ex, "HTTP/3 connection failed.");
                    }
                    finally
                    {
                        _http3Connections.TryRemove(id, out _);
                        _connectionSlots.Release();
                    }
                },
                CancellationToken.None);
            _http3Connections[id] = new Http3ConnectionEntry(conn, task);
        }
    }

    private async Task RunHttp3ConnectionAsync(QuicConnection connection, ElsieListenOptions ep, CancellationToken ct)
    {
        await using var conn = connection;
        var dispatch = new HostDispatch(
            _services,
            _dispatcher,
            _features,
            _serverOptions,
            _loggerFactory,
            _hasExternalLogger ? null : _console);
        var handler = new Http3Connection(_services, dispatch, _serverOptions, _log, _loggerFactory);
        await handler.RunAsync(conn, ct).ConfigureAwait(false);
    }

    /// <summary>Drains in-flight HTTP/3 connections at shutdown; aborts the stragglers after
    /// <see cref="ElsieServerOptions.ConnectionDrainTimeout"/> so no connection task outlives
    /// the server (orphaned tasks keep test processes alive).</summary>
    private async Task DrainHttp3ConnectionsAsync()
    {
        var entries = _http3Connections.Values.ToArray();
        if (entries.Length == 0)
        {
            return;
        }

        var drain = Task.WhenAll(entries.Select(static e => e.Task));
        var completed = await Task.WhenAny(drain, Task.Delay(_serverOptions.ConnectionDrainTimeout))
            .ConfigureAwait(false);
        if (completed == drain)
        {
            return;
        }

        var remaining = _http3Connections.Values.ToArray();
        _logger.LogWarning("HTTP/3 connection drain timed out with {Count} still active.", remaining.Length);
        foreach (var entry in remaining)
        {
            try { await entry.Connection.DisposeAsync().ConfigureAwait(false); }
            catch { /* ignore */ }
        }

        // Brief wait so aborted handlers unwind.
        try
        {
            await Task.WhenAny(
                Task.WhenAll(remaining.Select(static e => e.Task)),
                Task.Delay(TimeSpan.FromSeconds(1))).ConfigureAwait(false);
        }
        catch
        {
            // ignore
        }
    }
#pragma warning restore CA1416

    private void StartUnixListener(ElsieListenOptions ep, List<string> listeningUrls)
    {
        if (!Socket.OSSupportsUnixDomainSockets)
        {
            throw new PlatformNotSupportedException("Unix domain sockets are not supported on this platform.");
        }

        if (ep.UseHttps)
        {
            throw new InvalidOperationException("HTTPS is not supported on Unix domain sockets; terminate TLS on a reverse proxy.");
        }

        var path = Path.GetFullPath(ep.UnixSocketPath!);
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        if (File.Exists(path))
        {
            File.Delete(path);
        }

        var socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        socket.Bind(new UnixDomainSocketEndPoint(path));
        socket.Listen(Math.Max(1, _serverOptions.ListenBacklog));
        _unixListeners.Add(socket);
        _unixPaths.Add(path);

        // Force HTTP/1.1 only — no ALPN on UDS.
        ep.Protocols = ElsieHttpProtocols.Http1;
        ep.UseHttps = false;

        listeningUrls.Add($"http+unix://{path}");
        _acceptLoops.Add(AcceptUnixLoopAsync(socket, ep, _cts.Token));
    }

    public async Task RunAsync(CancellationToken cancellationToken = default)
    {
        await StartAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await Task.Delay(Timeout.Infinite, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        finally
        {
            await StopAsync().ConfigureAwait(false);
        }
    }

    public async Task StopAsync()
    {
        try
        {
            _cts.Cancel();
        }
        catch
        {
            // ignore
        }

        foreach (var listener in _listeners)
        {
            try
            {
                listener.Stop();
            }
            catch
            {
                // ignore
            }
        }

        foreach (var listener in _unixListeners)
        {
            try
            {
                listener.Dispose();
            }
            catch
            {
                // ignore
            }
        }

        foreach (var listener in _quicListeners)
        {
            try
            {
#pragma warning disable CA1416 // guarded at runtime by QuicListener.IsSupported + OS checks
                await listener.DisposeAsync().ConfigureAwait(false);
#pragma warning restore CA1416
            }
            catch
            {
                // ignore
            }
        }

        foreach (var path in _unixPaths)
        {
            try
            {
                if (File.Exists(path))
                {
                    File.Delete(path);
                }
            }
            catch
            {
                // ignore
            }
        }

        try
        {
            await Task.WhenAll(_acceptLoops).ConfigureAwait(false);
        }
        catch
        {
            // ignore
        }

#pragma warning disable CA1416 // guarded at runtime by QuicListener.IsSupported + OS checks
        await DrainHttp3ConnectionsAsync().ConfigureAwait(false);
#pragma warning restore CA1416

        // Drain in-flight connections
        var pending = _connections.Values.Select(c => c.Task).ToArray();
        if (pending.Length > 0)
        {
            var drain = Task.WhenAll(pending);
            var completed = await Task.WhenAny(drain, Task.Delay(_serverOptions.ConnectionDrainTimeout))
                .ConfigureAwait(false);
            if (completed != drain)
            {
                var remaining = _connections.Values.ToArray();
                _logger.LogWarning("Connection drain timed out with {Count} still active.", remaining.Length);

                if (_serverOptions.ShutdownAbortConnections)
                {
                    foreach (var entry in remaining)
                    {
                        try { entry.ConnectionCts.Cancel(); } catch { /* ignore */ }
                        try { entry.Socket.Dispose(); } catch { /* ignore */ }
                    }

                    // Brief wait so aborted handlers unwind.
                    try
                    {
                        await Task.WhenAny(Task.WhenAll(remaining.Select(e => e.Task)), Task.Delay(TimeSpan.FromSeconds(1)))
                            .ConfigureAwait(false);
                    }
                    catch
                    {
                        // ignore
                    }
                }
            }
        }
    }

    // IHostedService.StopAsync ignores the token — drain uses ConnectionDrainTimeout.
    Task IHostedService.StopAsync(CancellationToken cancellationToken) => StopAsync();

    public async ValueTask DisposeAsync()
    {
        await StopAsync().ConfigureAwait(false);
        _cts.Dispose();
        _connectionSlots.Dispose();
        if (_ownsServices && _services is IAsyncDisposable asyncDisp)
        {
            await asyncDisp.DisposeAsync().ConfigureAwait(false);
        }
        else if (_ownsServices && _services is IDisposable disp)
        {
            disp.Dispose();
        }
    }

    private async Task AcceptLoopAsync(TcpListener listener, ElsieListenOptions options, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            Socket socket;
            try
            {
                socket = await listener.AcceptSocketAsync(ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                break;
            }
            catch (ObjectDisposedException)
            {
                break;
            }
            catch (SocketException)
            {
                if (ct.IsCancellationRequested)
                {
                    break;
                }

                continue;
            }

            StartConnection(socket, options, applyTcpOptions: true, ct);
        }
    }

    private async Task AcceptUnixLoopAsync(Socket listener, ElsieListenOptions options, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            Socket socket;
            try
            {
                socket = await listener.AcceptAsync(ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                break;
            }
            catch (ObjectDisposedException)
            {
                break;
            }
            catch (SocketException)
            {
                if (ct.IsCancellationRequested)
                {
                    break;
                }

                continue;
            }

            StartConnection(socket, options, applyTcpOptions: false, ct);
        }
    }

    private void StartConnection(Socket socket, ElsieListenOptions options, bool applyTcpOptions, CancellationToken ct)
    {
        if (!_connectionSlots.Wait(0))
        {
            ElsieMetrics.ConnectionsRejected.Add(1);
            _logger.LogWarning("Rejecting connection: max concurrent connections reached.");
            RejectConnectionAsync(socket, ct);
            return;
        }

        if (_serverOptions.MaxConnectionsPerIp > 0 && !TryAcquirePerIp(socket))
        {
            ElsieMetrics.ConnectionsRejected.Add(1);
            _logger.LogWarning("Rejecting connection: per-IP connection limit reached.");
            _connectionSlots.Release();
            RejectConnectionAsync(socket, ct);
            return;
        }

        if (applyTcpOptions)
        {
            socket.NoDelay = true;
            ApplySocketOptions(socket);
        }

        ElsieMetrics.ActiveConnections.Add(1);
        var handler = new ConnectionHandler(
            _services,
            _dispatcher,
            _features,
            options,
            _serverOptions,
            _log,
            _logger,
            _loggerFactory,
            _hasExternalLogger ? null : _console);

        var id = Guid.NewGuid();
        var connectionCts = CancellationTokenSource.CreateLinkedTokenSource(ct);

        var task = Task.Run(async () =>
        {
            try
            {
                await handler.RunAsync(socket, connectionCts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // shutdown / disconnect
            }
            catch
            {
                try { socket.Dispose(); } catch { /* ignore */ }
            }
            finally
            {
                ElsieMetrics.ActiveConnections.Add(-1);
                _connectionSlots.Release();
                if (_serverOptions.MaxConnectionsPerIp > 0)
                {
                    ReleasePerIp(socket);
                }

                if (_connections.TryRemove(id, out var removed))
                {
                    try { removed.ConnectionCts.Dispose(); } catch { /* ignore */ }
                }
            }
        }, CancellationToken.None);

        _connections[id] = new ConnectionEntry(socket, connectionCts, task);
    }

    /// <summary>Writes a graceful HTTP/1.1 503 to an over-limit TCP connection before closing it.</summary>
    private static void RejectConnectionAsync(Socket socket, CancellationToken ct)
    {
        _ = Task.Run(async () =>
        {
            try
            {
                socket.NoDelay = true;
                using var rejectStream = new NetworkStream(socket, ownsSocket: false);
                const string body = "Service Unavailable";
                var response =
                    "HTTP/1.1 503 Service Unavailable\r\n" +
                    "Content-Type: text/plain; charset=utf-8\r\n" +
                    $"Content-Length: {body.Length}\r\n" +
                    "Connection: close\r\n" +
                    "\r\n" +
                    body;
                var bytes = System.Text.Encoding.UTF8.GetBytes(response);
                await rejectStream.WriteAsync(bytes, ct).ConfigureAwait(false);
                await rejectStream.FlushAsync(ct).ConfigureAwait(false);

                // Graceful close: signal EOF on our side, then drain inbound briefly.
                // Disposing with unread request bytes queued makes Windows RST the
                // connection, which discards the 503 before the client can read it.
                try { socket.Shutdown(SocketShutdown.Send); } catch { /* best effort */ }
                using var drainCts = new CancellationTokenSource(TimeSpan.FromMilliseconds(500));
                var drain = new byte[1024];
                while (await rejectStream.ReadAsync(drain, drainCts.Token).ConfigureAwait(false) > 0)
                {
                }
            }
            catch
            {
                // best effort — the peer may have already gone away
            }
            finally
            {
                try { socket.Dispose(); } catch { /* ignore */ }
            }
        }, CancellationToken.None);
    }

    private readonly ConcurrentDictionary<string, int> _perIpCounts = new();

    private bool TryAcquirePerIp(Socket socket)
    {
        var ip = GetRemoteIp(socket);
        if (ip is null)
        {
            return true;
        }

        while (true)
        {
            var current = _perIpCounts.GetOrAdd(ip, 0);
            if (current >= _serverOptions.MaxConnectionsPerIp)
            {
                return false;
            }

            if (_perIpCounts.TryUpdate(ip, current + 1, current))
            {
                return true;
            }
        }
    }

    private void ReleasePerIp(Socket socket)
    {
        var ip = GetRemoteIp(socket);
        if (ip is null)
        {
            return;
        }

        if (_perIpCounts.TryGetValue(ip, out var current) && current > 1)
        {
            _perIpCounts.TryUpdate(ip, current - 1, current);
        }
        else
        {
            _perIpCounts.TryRemove(ip, out _);
        }
    }

    private static string? GetRemoteIp(Socket socket)
    {
        try
        {
            return socket.RemoteEndPoint is IPEndPoint ip ? ip.Address.ToString() : null;
        }
        catch
        {
            return null;
        }
    }

    private void ApplySocketOptions(Socket socket)
    {
        if (!_serverOptions.TcpKeepAlive)
        {
            return;
        }

        try
        {
            socket.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.KeepAlive, true);

            var timeMs = (int)Math.Clamp(_serverOptions.TcpKeepAliveTime.TotalMilliseconds, 1, int.MaxValue);
            var intervalMs = (int)Math.Clamp(_serverOptions.TcpKeepAliveInterval.TotalMilliseconds, 1, int.MaxValue);

            if (OperatingSystem.IsWindows())
            {
                var bytes = new byte[12];
                BitConverter.TryWriteBytes(bytes.AsSpan(0, 4), (uint)1);
                BitConverter.TryWriteBytes(bytes.AsSpan(4, 4), (uint)timeMs);
                BitConverter.TryWriteBytes(bytes.AsSpan(8, 4), (uint)intervalMs);
                socket.IOControl(IOControlCode.KeepAliveValues, bytes, null);
            }
            else if (OperatingSystem.IsLinux())
            {
                const int solTcp = 6;
                const int tcpKeepIdle = 4;
                const int tcpKeepIntvl = 5;
                var idleSec = Math.Max(1, timeMs / 1000);
                var intvlSec = Math.Max(1, intervalMs / 1000);
                socket.SetRawSocketOption(solTcp, tcpKeepIdle, BitConverter.GetBytes(idleSec));
                socket.SetRawSocketOption(solTcp, tcpKeepIntvl, BitConverter.GetBytes(intvlSec));
            }
        }
        catch
        {
            // Keepalive tuning is best-effort.
        }
    }

    private static string FormatHost(IPEndPoint ep)
    {
        if (ep.Address.Equals(IPAddress.Any) || ep.Address.Equals(IPAddress.IPv6Any))
        {
            return $"localhost:{ep.Port}";
        }

        if (ep.Address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6)
        {
            return $"[{ep.Address}]:{ep.Port}";
        }

        return $"{ep.Address}:{ep.Port}";
    }

    private sealed class ConnectionEntry
    {
        public ConnectionEntry(Socket socket, CancellationTokenSource connectionCts, Task task)
        {
            Socket = socket;
            ConnectionCts = connectionCts;
            Task = task;
        }

        public Socket Socket { get; }
        public CancellationTokenSource ConnectionCts { get; }
        public Task Task { get; }
    }

#pragma warning disable CA1416 // only instantiated on QUIC-supported platforms
    private sealed class Http3ConnectionEntry
    {
        public Http3ConnectionEntry(QuicConnection connection, Task task)
        {
            Connection = connection;
            Task = task;
        }

        public QuicConnection Connection { get; }
        public Task Task { get; }
    }
#pragma warning restore CA1416
}
