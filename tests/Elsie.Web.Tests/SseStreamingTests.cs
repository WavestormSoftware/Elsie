using System.Net;
using System.Net.Http;
using System.Net.Quic;
using System.Net.Security;
using System.Net.Sockets;
using System.Runtime.Versioning;
using System.Security.Authentication;
using System.Text;
using Elsie.Web.Http3;
using Xunit;

namespace Elsie.Web.Tests;

/// <summary>
/// End-to-end SSE tests across HTTP/1.1, HTTP/2 and HTTP/3: default streaming headers,
/// spec-ordered events/comments, incremental delivery, and the handler cancellation signal on
/// client disconnect / server shutdown.
/// </summary>
public class SseStreamingTests
{
    private sealed class SseModule : ElsieModule
    {
        public static TaskCompletionSource Started = NewTcs();
        public static TaskCompletionSource Cancelled = NewTcs();
        public static volatile bool CancelObserved;

        public SseModule()
        {
            Get("/events", _ => ElsieResult.ServerSentEvents(async (sse, ct) =>
            {
                try
                {
                    await sse.WriteRetryAsync(1500, ct);
                    await sse.WriteCommentAsync("hello", ct);
                    await sse.WriteEventAsync(
                        "one",
                        eventName: "tick",
                        id: "1",
                        retryMs: 2500,
                        cancellationToken: ct);
                    await sse.WriteEventAsync(
                        new ElsieSseEvent("two\nlines", EventName: "tick", Id: "2"),
                        ct);
                    await sse.WriteHeartbeatAsync(ct);
                    Started.TrySetResult();
                    await Task.Delay(Timeout.InfiniteTimeSpan, ct);
                }
                catch (OperationCanceledException)
                {
                    CancelObserved = true;
                    Cancelled.TrySetResult();
                    throw;
                }
            }));
        }

        private static TaskCompletionSource NewTcs() =>
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public static void Reset()
        {
            Started = NewTcs();
            Cancelled = NewTcs();
            CancelObserved = false;
        }
    }

    [Fact]
    public async Task Sse_streams_over_http1_with_headers_events_and_disconnect_cancellation()
    {
        SseModule.Reset();
        await using var server = await ElsieApp.Create()
            .QuietConsole(false)
            .Listen(IPAddress.Loopback, 0)
            .Configure(o => o.ScanEntryAssembly = false)
            .Module<SseModule>()
            .StartAsync();

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        using var tcp = new TcpClient();
        await tcp.ConnectAsync(server.Endpoints[0].Address, server.Endpoints[0].Port, cts.Token);
        await using var ns = tcp.GetStream();
        await ns.WriteAsync(Encoding.ASCII.GetBytes(
            "GET /events HTTP/1.1\r\n" +
            "Host: localhost\r\n" +
            "Accept: text/event-stream\r\n" +
            "\r\n"), cts.Token);

        var collected = new StringBuilder();
        var buffer = new byte[4096];
        var headers = string.Empty;
        var headerEnd = -1;
        while (true)
        {
            var n = await ns.ReadAsync(buffer, cts.Token);
            Assert.NotEqual(0, n);
            collected.Append(Encoding.UTF8.GetString(buffer, 0, n));
            var text = collected.ToString();
            if (headerEnd < 0)
            {
                headerEnd = text.IndexOf("\r\n\r\n", StringComparison.Ordinal);
                if (headerEnd >= 0)
                {
                    headers = text[..headerEnd];
                }
            }

            if (headerEnd >= 0 &&
                text.Contains(": heartbeat", StringComparison.Ordinal) &&
                text.Contains("data: two", StringComparison.Ordinal))
            {
                break;
            }
        }

        Assert.Contains("HTTP/1.1 200", headers, StringComparison.Ordinal);
        Assert.Contains("Content-Type: text/event-stream", headers, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Cache-Control: no-cache", headers, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("X-Accel-Buffering: no", headers, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Transfer-Encoding: chunked", headers, StringComparison.OrdinalIgnoreCase);

        var body = collected.ToString();
        Assert.Contains("retry: 1500", body, StringComparison.Ordinal);
        Assert.Contains(": hello", body, StringComparison.Ordinal);
        Assert.Contains("id: 1", body, StringComparison.Ordinal);
        Assert.Contains("event: tick", body, StringComparison.Ordinal);
        Assert.Contains("data: one", body, StringComparison.Ordinal);
        Assert.Contains("data: two", body, StringComparison.Ordinal);
        Assert.Contains("data: lines", body, StringComparison.Ordinal);
        await SseModule.Started.Task.WaitAsync(TimeSpan.FromSeconds(5), cts.Token);

        // Abort (RST) the client connection: the handler's cancellation token must fire.
        tcp.Client.LingerState = new LingerOption(true, 0);
        tcp.Client.Close();
        await SseModule.Cancelled.Task.WaitAsync(TimeSpan.FromSeconds(10), cts.Token);
        Assert.True(SseModule.CancelObserved);
    }

    [Fact]
    public async Task Sse_stops_when_the_server_shuts_down()
    {
        SseModule.Reset();
        var server = await ElsieApp.Create()
            .QuietConsole(false)
            .Listen(IPAddress.Loopback, 0)
            .Configure(o => o.ScanEntryAssembly = false)
            .Server(o => o.ConnectionDrainTimeout = TimeSpan.FromSeconds(2))
            .Module<SseModule>()
            .StartAsync();

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        using var tcp = new TcpClient();
        await tcp.ConnectAsync(server.Endpoints[0].Address, server.Endpoints[0].Port, cts.Token);
        await using var ns = tcp.GetStream();
        await ns.WriteAsync(Encoding.ASCII.GetBytes(
            "GET /events HTTP/1.1\r\nHost: localhost\r\nAccept: text/event-stream\r\n\r\n"), cts.Token);
        var buffer = new byte[4096];
        var collected = new StringBuilder();
        while (!collected.ToString().Contains(": heartbeat", StringComparison.Ordinal))
        {
            var n = await ns.ReadAsync(buffer, cts.Token);
            Assert.NotEqual(0, n);
            collected.Append(Encoding.UTF8.GetString(buffer, 0, n));
        }

        await SseModule.Started.Task.WaitAsync(TimeSpan.FromSeconds(5), cts.Token);
        await server.DisposeAsync();
        await SseModule.Cancelled.Task.WaitAsync(TimeSpan.FromSeconds(10), cts.Token);
        Assert.True(SseModule.CancelObserved);
    }

    [Fact]
    public async Task Sse_streams_over_http2_and_cancels_on_client_disconnect()
    {
        SseModule.Reset();
        using var cert = TlsAndHttp2Tests.CreateSelfSignedForTests();
        await using var server = await ElsieApp.Create()
            .QuietConsole(false)
            .Listen(IPAddress.Loopback, 0, o =>
            {
                o.UseHttps = true;
                o.Certificate = cert;
                o.Protocols = ElsieHttpProtocols.Http1AndHttp2;
            })
            .Configure(o => o.ScanEntryAssembly = false)
            .Module<SseModule>()
            .StartAsync();

        using var client = CreateH2Client(server.Endpoints[0].Port);
        using var request = new HttpRequestMessage(HttpMethod.Get, "/events")
        {
            Version = HttpVersion.Version20,
            VersionPolicy = HttpVersionPolicy.RequestVersionExact
        };
        request.Headers.TryAddWithoutValidation("Accept", "text/event-stream");
        using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead);

        Assert.Equal(HttpVersion.Version20, response.Version);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/event-stream", response.Content.Headers.ContentType?.MediaType);
        Assert.True(
            response.Headers.TryGetValues("Cache-Control", out var cacheControl) &&
            cacheControl.Any(v => v.Contains("no-cache", StringComparison.OrdinalIgnoreCase)),
            "Cache-Control: no-cache header expected");
        Assert.True(
            response.Headers.TryGetValues("X-Accel-Buffering", out var buffering) &&
            buffering.Any(v => v.Equals("no", StringComparison.OrdinalIgnoreCase)),
            "X-Accel-Buffering: no header expected");

        using var readCts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        await using var body = await response.Content.ReadAsStreamAsync(readCts.Token);
        using var reader = new StreamReader(body, Encoding.UTF8);
        var lines = new List<string>();
        while (true)
        {
            var line = await reader.ReadLineAsync(readCts.Token);
            Assert.NotNull(line);
            lines.Add(line!);
            if (line == ": heartbeat")
            {
                break;
            }
        }

        Assert.Contains("retry: 1500", lines);
        Assert.Contains(": hello", lines);
        Assert.Contains("id: 1", lines);
        Assert.Contains("event: tick", lines);
        Assert.Contains("data: one", lines);
        Assert.Contains("data: two", lines);
        Assert.Contains("data: lines", lines);
        await SseModule.Started.Task.WaitAsync(TimeSpan.FromSeconds(5), readCts.Token);

        // Disposing the incomplete response stream aborts the h2 stream (RST_STREAM).
        response.Dispose();
        client.Dispose();
        await SseModule.Cancelled.Task.WaitAsync(TimeSpan.FromSeconds(10), readCts.Token);
        Assert.True(SseModule.CancelObserved);
    }

    [Fact]
    [SupportedOSPlatform("linux")]
    [SupportedOSPlatform("macOS")]
    [SupportedOSPlatform("windows")]
    public async Task Sse_streams_over_http3_and_cancels_on_client_abort()
    {
        if (!QuicListener.IsSupported)
        {
            return; // libmsquic absent locally — exercised in CI (http3.yml installs it).
        }

        await H3TestDeadline.RunAsync(async ct =>
        {
            SseModule.Reset();
            using var cert = TlsAndHttp2Tests.CreateSelfSignedForTests();
            var port = FindFreePort();
            await using var server = await ElsieApp.Create()
                .QuietConsole(false)
                .Listen(IPAddress.Loopback, port, o =>
                {
                    o.UseHttps = true;
                    o.Certificate = cert;
                    o.EnableHttp3 = true;
                })
                .Configure(o => o.ScanEntryAssembly = false)
                .Module<SseModule>()
                .StartAsync();

            var quic = new QuicClientConnectionOptions
            {
                RemoteEndPoint = new IPEndPoint(IPAddress.Loopback, port),
                ClientAuthenticationOptions = new SslClientAuthenticationOptions
                {
                    ApplicationProtocols = [SslApplicationProtocol.Http3],
                    RemoteCertificateValidationCallback = static (_, _, _, _) => true
                },
                DefaultStreamErrorCode = 0x0100,
                DefaultCloseErrorCode = 0x0100,
                MaxInboundBidirectionalStreams = 100,
                MaxInboundUnidirectionalStreams = 100
            };

            await using var connection = await QuicConnection.ConnectAsync(quic, ct);
            await using var control = await connection.OpenOutboundStreamAsync(QuicStreamType.Unidirectional, ct);
            await control.WriteAsync(new byte[] { 0x00 }, ct);
            await using var request = await connection.OpenOutboundStreamAsync(QuicStreamType.Bidirectional, ct);

            var encoder = new QpackEncoder(encoderStream: null);
            var block = encoder.EncodeFieldSection(
                [
                    (":method", "GET"),
                    (":scheme", "https"),
                    (":path", "/events"),
                    (":authority", $"127.0.0.1:{port}"),
                    ("accept", "text/event-stream")
                ],
                streamId: 0);
            await Http3FrameWriter.WriteAsync(
                request,
                new Http3Frame(Http3FrameType.Headers, block),
                ct);
            request.CompleteWrites();

            var decoder = new QpackDecoder(maxCapacity: 0, decoderStream: null);
            string? status = null;
            string? contentType = null;
            string? cacheControl = null;
            string? accelBuffering = null;
            var payload = new StringBuilder();
            while (true)
            {
                var frame = await Http3FrameReader.ReadAsync(request, ct);
                Assert.NotNull(frame);
                if (frame.Value.Type == Http3FrameType.Headers && status is null)
                {
                    var fields = decoder.DecodeHeaderBlock(frame.Value.Payload.Span).Fields!;
                    foreach (var (name, value) in fields)
                    {
                        switch (name)
                        {
                            case ":status":
                                status = value;
                                break;
                            case "content-type":
                                contentType = value;
                                break;
                            case "cache-control":
                                cacheControl = value;
                                break;
                            case "x-accel-buffering":
                                accelBuffering = value;
                                break;
                        }
                    }
                }
                else if (frame.Value.Type == Http3FrameType.Data)
                {
                    payload.Append(Encoding.UTF8.GetString(frame.Value.Payload.Span));
                }

                var text = payload.ToString();
                if (text.Contains(": heartbeat", StringComparison.Ordinal) &&
                    text.Contains("data: two", StringComparison.Ordinal))
                {
                    break;
                }
            }

            Assert.Equal("200", status);
            Assert.Contains("text/event-stream", contentType, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("no-cache", cacheControl, StringComparison.OrdinalIgnoreCase);
            Assert.Equal("no", accelBuffering);
            var body = payload.ToString();
            Assert.Contains("data: one", body, StringComparison.Ordinal);
            Assert.Contains("data: lines", body, StringComparison.Ordinal);
            Assert.Contains(": heartbeat", body, StringComparison.Ordinal);
            await SseModule.Started.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);

            // Abort the request stream (STOP_SENDING / RESET_STREAM): handler token fires.
            request.Abort(QuicAbortDirection.Both, 0x0100);
            await SseModule.Cancelled.Task.WaitAsync(TimeSpan.FromSeconds(10), ct);
            Assert.True(SseModule.CancelObserved);
        });
    }

    private static HttpClient CreateH2Client(int port)
    {
        var ssl = new SslClientAuthenticationOptions
        {
            RemoteCertificateValidationCallback = static (_, _, _, _) => true,
            ApplicationProtocols = [SslApplicationProtocol.Http2, SslApplicationProtocol.Http11]
        };
        var handler = new SocketsHttpHandler
        {
            SslOptions = ssl,
            EnableMultipleHttp2Connections = true
        };
        return new HttpClient(handler)
        {
            BaseAddress = new Uri($"https://127.0.0.1:{port}/"),
            DefaultRequestVersion = HttpVersion.Version20,
            DefaultVersionPolicy = HttpVersionPolicy.RequestVersionExact
        };
    }

    private static int FindFreePort()
    {
        using var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        return ((IPEndPoint)probe.LocalEndpoint).Port;
    }
}
