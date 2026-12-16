using System.Net;
using System.Net.Sockets;
using System.Text;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Elsie.Web.Tests;

public class RequestPathQcTests
{
    private sealed class Tracker
    {
        public TaskCompletionSource<bool> Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource<bool> Cancelled { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    private sealed class WebSocketModule : ElsieModule
    {
        public WebSocketModule(Tracker tracker)
        {
            Get("/ws", () => ElsieResult.WebSocket(async (ws, ct) =>
            {
                tracker.Started.TrySetResult(true);
                try
                {
                    await Task.Delay(Timeout.InfiniteTimeSpan, ct).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    tracker.Cancelled.TrySetResult(true);
                }
            }));
            Post("/ws", () => ElsieResult.WebSocket(async (ws, ct) =>
            {
                try
                {
                    await Task.Delay(Timeout.InfiniteTimeSpan, ct).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                }
            }));
            Get("/ping", () => "pong");
        }
    }

    [Fact]
    public async Task WebSocket_handler_cancellation_observes_client_disconnect()
    {
        var tracker = new Tracker();
        await using var server = await ElsieApp.Create()
            .QuietConsole(false)
            .Listen(IPAddress.Loopback, 0)
            .Configure(o => o.ScanEntryAssembly = false)
            .Services(s => s.AddSingleton(tracker))
            .Module<WebSocketModule>()
            .StartAsync();

        using var tcp = new TcpClient();
        await tcp.ConnectAsync(IPAddress.Loopback, server.Endpoints[0].Port);
        var stream = tcp.GetStream();
        var handshake =
            "GET /ws HTTP/1.1\r\n" +
            "Host: 127.0.0.1\r\n" +
            "Connection: Upgrade\r\n" +
            "Upgrade: websocket\r\n" +
            "Sec-WebSocket-Version: 13\r\n" +
            "Sec-WebSocket-Key: dGhlIHNhbXBsZSBub25jZQ==\r\n\r\n";
        await stream.WriteAsync(Encoding.ASCII.GetBytes(handshake));

        var response = new byte[1024];
        using var readCts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var read = await stream.ReadAsync(response.AsMemory(), readCts.Token);
        Assert.Contains("101 Switching Protocols", Encoding.ASCII.GetString(response, 0, read), StringComparison.Ordinal);
        await tracker.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));

        tcp.Client.LingerState = new LingerOption(true, 0);
        // Close the socket directly: TcpClient.Close() disposes the NetworkStream first,
        // which shuts the connection down gracefully on Windows instead of sending an RST.
        tcp.Client.Close();

        var completed = await Task.WhenAny(tracker.Cancelled.Task, Task.Delay(TimeSpan.FromSeconds(5)));
        Assert.Same(tracker.Cancelled.Task, completed);
        Assert.True(await tracker.Cancelled.Task);
    }

    [Fact]
    public async Task Early_exit_with_unread_body_returns_400_and_keeps_server_healthy()
    {
        await using var server = await ElsieApp.Create()
            .QuietConsole(false)
            .Listen(IPAddress.Loopback, 0)
            .Configure(o => o.ScanEntryAssembly = false)
            .Services(s => s.AddSingleton(new Tracker()))
            .Module<WebSocketModule>()
            .StartAsync();

        var port = server.Endpoints[0].Port;
        using (var tcp = new TcpClient())
        {
            await tcp.ConnectAsync(IPAddress.Loopback, port);
            await using var stream = tcp.GetStream();
            var raw =
                "POST /ws HTTP/1.1\r\n" +
                "Host: 127.0.0.1\r\n" +
                "Content-Length: 5\r\n" +
                "Connection: keep-alive\r\n\r\n" +
                "hello";
            await stream.WriteAsync(Encoding.ASCII.GetBytes(raw));
            var buffer = new byte[2048];
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(3));
            var total = 0;
            while (true)
            {
                var n = await stream.ReadAsync(buffer.AsMemory(total, buffer.Length - total), cts.Token);
                if (n == 0)
                {
                    break;
                }

                total += n;
            }

            var response = Encoding.ASCII.GetString(buffer, 0, total);
            Assert.StartsWith("HTTP/1.1 400", response, StringComparison.Ordinal);
        }

        using (var tcp = new TcpClient())
        {
            await tcp.ConnectAsync(IPAddress.Loopback, port);
            await using var stream = tcp.GetStream();
            await stream.WriteAsync(Encoding.ASCII.GetBytes("GET /ping HTTP/1.1\r\nHost: 127.0.0.1\r\nConnection: close\r\n\r\n"));
            var buffer = new byte[2048];
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(3));
            var n = await stream.ReadAsync(buffer.AsMemory(), cts.Token);
            var response = Encoding.ASCII.GetString(buffer, 0, n);
            Assert.StartsWith("HTTP/1.1 200", response, StringComparison.Ordinal);
            Assert.Contains("pong", response, StringComparison.Ordinal);
        }
    }
}
