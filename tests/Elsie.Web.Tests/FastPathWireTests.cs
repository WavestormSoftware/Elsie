using System.Text;
using Elsie.Web.Http;
using Xunit;

namespace Elsie.Web.Tests;

public class FastPathWireTests
{
    [Fact]
    public async Task ReadAsyncValueTask_matches_ReadAsync_for_headers_query_and_body()
    {
        var body = "{\"name\":\"Ada\",\"age\":37}";
        var raw =
            "POST /echo?name=A%20B&role=x+y&tag=1&tag=2 HTTP/1.1\r\n" +
            "Host: localhost\r\n" +
            "X-Large: " + new string('L', 3000) + "\r\n" +
            "X-Dup: one\r\n" +
            "x-dup: two\r\n" +
            "Content-Type: application/json\r\n" +
            $"Content-Length: {body.Length}\r\n" +
            "Connection: keep-alive\r\n" +
            "\r\n" +
            body;

        await using var taskStream = new MemoryStream(Encoding.ASCII.GetBytes(raw));
        var taskReader = new Http1RequestReader(taskStream);
        var expected = await taskReader.ReadAsync(CancellationToken.None);
        taskReader.DisposeBuffer();

        await using var valueTaskStream = new MemoryStream(Encoding.ASCII.GetBytes(raw));
        var valueTaskReader = new Http1RequestReader(valueTaskStream);
        var actual = await valueTaskReader.ReadAsyncValueTask(CancellationToken.None);
        Assert.NotNull(actual);
        Assert.Equal(new string('L', 3000), actual!.Headers["X-Large"][0]);
        Assert.Equal(["one", "two"], actual.Headers["X-Dup"]);
        Assert.Equal("A B", actual.QueryValues["name"][0]);
        Assert.Equal("x y", actual.QueryValues["role"][0]);
        Assert.Equal(["1", "2"], actual.QueryValues["tag"]);
        Assert.Equal("application/json", actual.ContentType);
        Assert.Equal(body.Length, actual.ContentLength);
        Assert.True(actual.KeepAlive);
        using var reader = new StreamReader(actual.Body);
        Assert.Equal(body, await reader.ReadToEndAsync());
        valueTaskReader.DisposeBuffer();

        Assert.NotNull(expected);
        Assert.Equal(expected!.Headers["X-Dup"], actual.Headers["X-Dup"]);
        Assert.Equal(expected.QueryValues["tag"], actual.QueryValues["tag"]);
        Assert.Equal(expected.KeepAlive, actual.KeepAlive);
    }

    [Fact]
    public async Task Empty_content_length_body_is_accepted()
    {
        var raw =
            "POST /empty HTTP/1.1\r\n" +
            "Host: localhost\r\n" +
            "Content-Length: 0\r\n" +
            "Connection: close\r\n" +
            "\r\n";
        await using var stream = new MemoryStream(Encoding.ASCII.GetBytes(raw));
        var reader = new Http1RequestReader(stream);
        var req = await reader.ReadAsyncValueTask(CancellationToken.None);

        Assert.NotNull(req);
        Assert.Equal(0, req!.ContentLength);
        Assert.False(req.KeepAlive);
        using var ms = new MemoryStream();
        await req.Body.CopyToAsync(ms);
        Assert.Empty(ms.ToArray());
        reader.DisposeBuffer();
    }

    [Fact]
    public async Task Large_header_at_limit_is_preserved_byte_for_byte()
    {
        var raw =
            "GET /large HTTP/1.1\r\n" +
            "Host: localhost\r\n" +
            "X-Big: " + new string('a', 4000) + "\r\n" +
            "\r\n";
        await using var stream = new MemoryStream(Encoding.ASCII.GetBytes(raw));
        var reader = new Http1RequestReader(stream, maxHeaderBytes: Encoding.ASCII.GetByteCount(raw));
        var req = await reader.ReadAsyncValueTask(CancellationToken.None);

        Assert.NotNull(req);
        Assert.Equal(new string('a', 4000), req!.Headers["X-Big"][0]);
        reader.DisposeBuffer();
    }

    [Fact]
    public void ParseQuery_handles_empty_and_missing_values()
    {
        var empty = Http1RequestReader.ParseQuery("?");
        Assert.Empty(empty);

        var map = Http1RequestReader.ParseQuery("?a=1&flag&empty=&plus=a+b&enc=%2F");
        Assert.Equal("1", map["a"][0]);
        Assert.Equal("", map["flag"][0]);
        Assert.Equal("", map["empty"][0]);
        Assert.Equal("a b", map["plus"][0]);
        Assert.Equal("/", map["enc"][0]);
    }

    [Fact]
    public async Task WriteAsync_emits_same_status_headers_and_empty_body()
    {
        var headers = new ElsieHeaders();
        headers.Add("Set-Cookie", "a=1");
        headers.Add("Set-Cookie", "b=2");
        headers.Set("X-Large", new string('Z', 3000));
        var response = ElsieHttpResponse.Create(
            204, null, headers, null, bodyWriter: null, webSocketHandler: null,
            trailers: null, earlyHints: null, webSocketSubprotocols: null);

        await using var stream = new MemoryStream();
        await Http1ResponseWriter.WriteAsync(stream, response, "HTTP/1.1", keepAlive: false, headRequest: false, CancellationToken.None);
        var raw = Encoding.ASCII.GetString(stream.ToArray());

        Assert.StartsWith("HTTP/1.1 204 No Content\r\n", raw, StringComparison.Ordinal);
        Assert.Contains("Set-Cookie: a=1\r\nSet-Cookie: b=2\r\n", raw, StringComparison.Ordinal);
        Assert.Contains("X-Large: " + new string('Z', 3000) + "\r\n", raw, StringComparison.Ordinal);
        Assert.Contains("Connection: close\r\n", raw, StringComparison.Ordinal);
        Assert.DoesNotContain("Content-Length:", raw, StringComparison.Ordinal);
        Assert.EndsWith("\r\n\r\n", raw, StringComparison.Ordinal);
    }

    [Fact]
    public async Task WriteAsync_combines_small_body_and_writes_large_body_after_headers()
    {
        var smallBytes = Encoding.UTF8.GetBytes("Hello, World!");
        var smallHeaders = new ElsieHeaders();
        smallHeaders.Set("X-Test", "1");
        var smallResponse = ElsieHttpResponse.Create(
            200, "text/plain; charset=utf-8", smallHeaders, smallBytes, bodyWriter: null, webSocketHandler: null,
            trailers: null, earlyHints: null, webSocketSubprotocols: null);
        await using var smallStream = new MemoryStream();
        await Http1ResponseWriter.WriteAsync(smallStream, smallResponse, "HTTP/1.1", keepAlive: true, headRequest: false, CancellationToken.None);
        var smallRaw = Encoding.UTF8.GetString(smallStream.ToArray());
        Assert.Contains("\r\nContent-Length: 13\r\n", smallRaw, StringComparison.Ordinal);
        Assert.Contains("\r\nConnection: keep-alive\r\n", smallRaw, StringComparison.Ordinal);
        Assert.EndsWith("\r\n\r\nHello, World!", smallRaw, StringComparison.Ordinal);

        var largeBytes = Enumerable.Repeat((byte)'x', 20_000).ToArray();
        var largeResponse = ElsieHttpResponse.Create(
            200, "application/octet-stream", new ElsieHeaders(), largeBytes, bodyWriter: null, webSocketHandler: null,
            trailers: null, earlyHints: null, webSocketSubprotocols: null);
        await using var largeStream = new MemoryStream();
        await Http1ResponseWriter.WriteAsync(largeStream, largeResponse, "HTTP/1.1", keepAlive: false, headRequest: false, CancellationToken.None);
        var all = largeStream.ToArray();
        var separator = Encoding.ASCII.GetBytes("\r\n\r\n");
        var split = all.AsSpan().IndexOf(separator);
        Assert.True(split > 0);
        Assert.Contains("Content-Length: 20000", Encoding.ASCII.GetString(all, 0, split), StringComparison.Ordinal);
        Assert.Equal(largeBytes, all[(split + separator.Length)..].ToArray());
    }

    [Fact]
    public async Task BufferBodyAsync_consumes_fully_prefixed_body_without_reading_network()
    {
        var body = Encoding.UTF8.GetBytes("{\"name\":\"Ada\",\"age\":37}");
        await using var network = new MemoryStream();
        await using var stream = new ElsieRequestBodyStream(network, body.Length, TimeSpan.Zero, body);
        var request = new ElsieRequest("POST", "/echo", body: stream);

        var buffered = await request.BufferBodyAsync();

        Assert.Equal(body, buffered);
        Assert.True(((IDrainableRequestBody)stream).IsFullyConsumed);
        Assert.Same(buffered, await request.BufferBodyAsync());
    }

    [Fact]
    public async Task BufferBodyAsync_reads_network_rest_when_prefix_is_partial()
    {
        var prefix = Encoding.UTF8.GetBytes("{\"name\":");
        var rest = Encoding.UTF8.GetBytes("\"Ada\"}");
        await using var network = new MemoryStream(rest);
        await using var stream = new ElsieRequestBodyStream(network, prefix.Length + rest.Length, TimeSpan.Zero, prefix);
        var request = new ElsieRequest("POST", "/echo", body: stream);

        var buffered = await request.BufferBodyAsync();

        Assert.Equal("{\"name\":\"Ada\"}", Encoding.UTF8.GetString(buffered));
        Assert.True(((IDrainableRequestBody)stream).IsFullyConsumed);
    }

    [Fact]
    public async Task WriteAsync_preserves_header_and_cookie_response_contract()
    {
        var headers = new ElsieHeaders();
        headers.Set("X-Benchmark", "elsie");
        var body = Encoding.UTF8.GetBytes("Hello, World!");
        var response = ElsieHttpResponse.Create(
            200, "text/plain; charset=utf-8", headers, body, bodyWriter: null, webSocketHandler: null,
            trailers: null, earlyHints: null, webSocketSubprotocols: null);
        await using var stream = new MemoryStream();

        await Http1ResponseWriter.WriteAsync(stream, response, "HTTP/1.1", keepAlive: true, headRequest: false, CancellationToken.None);

        var raw = Encoding.UTF8.GetString(stream.ToArray());
        Assert.StartsWith("HTTP/1.1 200 OK\r\n", raw, StringComparison.Ordinal);
        Assert.Contains("X-Benchmark: elsie\r\n", raw, StringComparison.Ordinal);
        Assert.Contains("Content-Type: text/plain; charset=utf-8\r\n", raw, StringComparison.Ordinal);
        Assert.Contains("Content-Length: 13\r\n", raw, StringComparison.Ordinal);
        Assert.EndsWith("\r\n\r\nHello, World!", raw, StringComparison.Ordinal);
    }
}
