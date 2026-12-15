using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using Elsie;
using Elsie.Endpoints;
using Elsie.Web;
using Xunit;

namespace Elsie.Web.Tests;

public class LoopbackConcurrencyTests
{
    private static async Task<string> ReadUntilAsync(Stream stream, string marker)
    {
        var buffer = new byte[4096];
        var sb = new StringBuilder();
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        while (!sb.ToString().Contains(marker, StringComparison.Ordinal))
        {
            var read = await stream.ReadAsync(buffer, cts.Token);
            if (read == 0)
            {
                break;
            }

            sb.Append(Encoding.ASCII.GetString(buffer, 0, read));
        }

        return sb.ToString();
    }

    [Fact]
    public async Task Parallel_loopback_requests_on_new_paths_stay_correct()
    {
        var file = Path.Combine(Path.GetTempPath(), "elsie-conc-" + Guid.NewGuid().ToString("N") + ".txt");
        await File.WriteAllTextAsync(file, "concurrent-file");

        await using var server = await ElsieApp.Create()
            .QuietConsole(false)
            .Listen(IPAddress.Loopback, 0)
            .Configure(o => o.ScanEntryAssembly = false)
            .Services(s => s.AddElsieSession(o => o.CookieName = "sid"))
            .Get("/item/{id:int}", (int id, string? tag = null) => new { id, tag })
            .Get("/file", () => ElsieResults.File(file))
            .Get("/session", (ElsieContext ctx) =>
            {
                var session = ctx.Session();
                var n = (session.Get<int?>("n") ?? 0) + 1;
                session.Set("n", n);
                return $"n={n}";
            })
            .StartAsync();
        using var handler = new SocketsHttpHandler { MaxConnectionsPerServer = 256 };
        using var client = new HttpClient(handler)
        {
            BaseAddress = server.CreateClient().BaseAddress,
            Timeout = TimeSpan.FromSeconds(30)
        };

        // Warm the routes and the connection pipeline so JIT/first-use cost is not measured as load.
        foreach (var warm in new[] { "/item/0?tag=warm", "/file", "/missing" })
        {
            using var _ = await client.GetAsync(warm);
        }

        await Task.WhenAll(Enumerable.Range(0, 8).Select(async i =>
        {
            using var _ = await client.GetAsync(i % 2 == 0 ? "/item/1?tag=w" : "/file");
        }));

        var failures = new ConcurrentBag<string>();
        var tasks = Enumerable.Range(0, 64).Select(async i =>
        {
            try
            {
                switch (i % 4)
                {
                    case 0:
                        {
                            using var response = await client.GetAsync($"/item/{i}?tag=t{i}");
                            var body = await response.Content.ReadAsStringAsync();
                            if (response.StatusCode != HttpStatusCode.OK || !body.Contains($"\"id\":{i}", StringComparison.Ordinal) ||
                                !body.Contains($"\"tag\":\"t{i}\"", StringComparison.Ordinal))
                            {
                                failures.Add($"/item/{i}: {response.StatusCode} {body}");
                            }

                            break;
                        }
                    case 1:
                        {
                            using var response = await client.GetAsync("/file");
                            var body = await response.Content.ReadAsStringAsync();
                            if (response.StatusCode != HttpStatusCode.OK || body != "concurrent-file")
                            {
                                failures.Add($"/file: {response.StatusCode} {body}");
                            }

                            break;
                        }
                    case 2:
                        {
                            using var request = new HttpRequestMessage(HttpMethod.Get, "/session");
                            request.Headers.TryAddWithoutValidation("Cookie", "sid=bad" + i);
                            using var response = await client.SendAsync(request);
                            var body = await response.Content.ReadAsStringAsync();
                            if (response.StatusCode != HttpStatusCode.OK || body != "n=1")
                            {
                                failures.Add($"/session: {response.StatusCode} {body}");
                            }

                            break;
                        }
                    default:
                        {
                            using var response = await client.GetAsync("/missing");
                            if (response.StatusCode != HttpStatusCode.NotFound)
                            {
                                failures.Add($"/missing: {response.StatusCode}");
                            }

                            break;
                        }
                }
            }
            catch (Exception ex)
            {
                failures.Add($"request {i}: {ex.GetType().Name} {ex.Message}");
            }
        });

        await Task.WhenAll(tasks);
        Assert.Empty(failures);
    }

    [Fact]
    public async Task WebSocket_upgrade_with_disallowed_origin_is_403()
    {
        await using var server = await ElsieApp.Create()
            .QuietConsole(false)
            .Listen(IPAddress.Loopback, 0)
            .Configure(o => o.ScanEntryAssembly = false)
            .Server(o => o.WebSocket.AllowedOrigins.Add("https://allowed.example"))
            .Get("/ws", () => ElsieResult.WebSocket(async (socket, ct) =>
            {
                await socket.SendTextAsync("hi", ct);
            }))
            .StartAsync();
        using var client = server.CreateClient();
        using var tcp = new TcpClient();
        await tcp.ConnectAsync(IPAddress.Loopback, client.BaseAddress!.Port);
        var stream = tcp.GetStream();

        static string Upgrade(string origin)
        {
            var key = Convert.ToBase64String(RandomNumberGenerator.GetBytes(16));
            return $"GET /ws HTTP/1.1\r\nHost: 127.0.0.1\r\nUpgrade: websocket\r\nConnection: Upgrade\r\n" +
                   $"Sec-WebSocket-Key: {key}\r\nSec-WebSocket-Version: 13\r\nOrigin: {origin}\r\n\r\n";
        }

        var bad = Encoding.ASCII.GetBytes(Upgrade("https://evil.example"));
        await stream.WriteAsync(bad);
        var badResponse = await ReadUntilAsync(stream, "\r\n\r\n");
        Assert.StartsWith("HTTP/1.1 403", badResponse, StringComparison.Ordinal);
        tcp.Close();

        using var tcp2 = new TcpClient();
        await tcp2.ConnectAsync(IPAddress.Loopback, client.BaseAddress!.Port);
        var stream2 = tcp2.GetStream();
        var good = Encoding.ASCII.GetBytes(Upgrade("https://allowed.example"));
        await stream2.WriteAsync(good);
        var goodResponse = await ReadUntilAsync(stream2, "\r\n\r\n");
        Assert.StartsWith("HTTP/1.1 101", goodResponse, StringComparison.Ordinal);
    }
}
