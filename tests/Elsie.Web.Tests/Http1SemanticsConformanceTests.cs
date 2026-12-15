using System.Net.Sockets;
using System.Text;
using Elsie.Testing;
using Xunit;

namespace Elsie.Web.Tests;

public class Http1SemanticsConformanceTests
{
    public sealed record EchoBody(string Name);

    public sealed class SemanticsModule : ElsieModule
    {
        public SemanticsModule()
        {
            Get("/ping", () => "pong");
            Post("/echo-json", (EchoBody body) => new { body.Name });
        }
    }

    private static ElsieTestHost CreateHost(Action<ElsieServerOptions>? serverOptions = null) =>
        ElsieTestHost.Create(s => s.AddElsieModule<SemanticsModule>(), serverOptions);

    private static async Task<string> RawAsync(ElsieTestHost host, string raw)
    {
        var ep = host.Endpoints[0];
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        using var tcp = new TcpClient();
        await tcp.ConnectAsync(ep.Address, ep.Port, cts.Token);
        var ns = tcp.GetStream();
        await ns.WriteAsync(Encoding.ASCII.GetBytes(raw), cts.Token);

        using var ms = new MemoryStream();
        var buffer = new byte[4096];
        while (true)
        {
            var n = await ns.ReadAsync(buffer, cts.Token);
            if (n <= 0)
            {
                break;
            }

            ms.Write(buffer, 0, n);
        }

        return Encoding.UTF8.GetString(ms.ToArray());
    }

    [Fact]
    public async Task H1_responses_carry_a_valid_Date_header()
    {
        await using var host = CreateHost();

        var raw = await RawAsync(host, "GET /ping HTTP/1.1\r\nHost: localhost\r\nConnection: close\r\n\r\n");

        Assert.StartsWith("HTTP/1.1 200", raw, StringComparison.Ordinal);
        var dateLine = raw
            .Split("\r\n", StringSplitOptions.RemoveEmptyEntries)
            .FirstOrDefault(static l => l.StartsWith("Date: ", StringComparison.OrdinalIgnoreCase));
        Assert.NotNull(dateLine);
        Assert.True(
            DateTimeOffset.TryParse(dateLine!["Date: ".Length..], System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AssumeUniversal, out _),
            $"Date header is not a valid HTTP-date: {dateLine}");
    }

    [Fact]
    public async Task H1_unsupported_expect_returns_417()
    {
        await using var host = CreateHost();

        var raw = await RawAsync(
            host,
            "POST /echo-json HTTP/1.1\r\nHost: localhost\r\nExpect: magic\r\nContent-Length: 0\r\nConnection: close\r\n\r\n");

        Assert.StartsWith("HTTP/1.1 417", raw, StringComparison.Ordinal);
        Assert.Contains("application/problem+json", raw, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task H1_100_continue_is_still_supported()
    {
        await using var host = CreateHost();
        const string body = "{\"name\":\"ada\"}";

        var raw = await RawAsync(
            host,
            "POST /echo-json HTTP/1.1\r\nHost: localhost\r\nExpect: 100-continue\r\n" +
            "Content-Type: application/json\r\nContent-Length: 14\r\nConnection: close\r\n\r\n" + body);

        Assert.Contains("HTTP/1.1 100 Continue", raw, StringComparison.Ordinal);
        Assert.Contains("HTTP/1.1 200", raw, StringComparison.Ordinal);
        Assert.Contains("\"name\":\"ada\"", raw, StringComparison.Ordinal);
    }

    [Fact]
    public async Task H1_unknown_method_and_trace_return_501()
    {
        await using var host = CreateHost();

        var trace = await RawAsync(host, "TRACE /ping HTTP/1.1\r\nHost: localhost\r\nConnection: close\r\n\r\n");
        Assert.StartsWith("HTTP/1.1 501", trace, StringComparison.Ordinal);
        Assert.Contains("application/problem+json", trace, StringComparison.OrdinalIgnoreCase);

        var brew = await RawAsync(host, "BREW /ping HTTP/1.1\r\nHost: localhost\r\nConnection: close\r\n\r\n");
        Assert.StartsWith("HTTP/1.1 501", brew, StringComparison.Ordinal);
    }

    [Fact]
    public async Task H1_wrong_method_returns_405_with_allow()
    {
        await using var host = CreateHost();

        var raw = await RawAsync(host, "POST /ping HTTP/1.1\r\nHost: localhost\r\nContent-Length: 0\r\nConnection: close\r\n\r\n");

        Assert.StartsWith("HTTP/1.1 405", raw, StringComparison.Ordinal);
        Assert.Contains("Allow: GET, HEAD", raw, StringComparison.Ordinal);
        Assert.Contains("application/problem+json", raw, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task H1_oversized_headers_return_431()
    {
        await using var host = CreateHost(o => o.MaxHeaderBytes = 256);
        var big = new string('a', 600);

        var raw = await RawAsync(
            host,
            $"GET /ping HTTP/1.1\r\nHost: localhost\r\nX-Big: {big}\r\nConnection: close\r\n\r\n");

        Assert.StartsWith("HTTP/1.1 431", raw, StringComparison.Ordinal);
    }
}
