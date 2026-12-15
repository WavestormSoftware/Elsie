using System.Text;
using Xunit;

namespace Elsie.Tests;

public class SseWriterTests
{
    private static async Task<string> WriteAsync(Func<ElsieSseWriter, Task> write)
    {
        using var stream = new MemoryStream();
        var writer = new ElsieSseWriter(stream);
        await write(writer);
        return Encoding.UTF8.GetString(stream.ToArray());
    }

    [Fact]
    public async Task Event_fields_are_emitted_in_order()
    {
        var output = await WriteAsync(w => w.WriteEventAsync("hello", eventName: "greeting", id: "7", retryMs: 1500));

        Assert.Equal("id: 7\nevent: greeting\nretry: 1500\ndata: hello\n\n", output);
    }

    [Fact]
    public async Task Multi_line_data_is_split_into_data_lines()
    {
        var output = await WriteAsync(w => w.WriteEventAsync("a\nb\nc"));

        Assert.Equal("data: a\ndata: b\ndata: c\n\n", output);
    }

    [Fact]
    public async Task Event_record_overload_writes_the_same_wire_format()
    {
        var output = await WriteAsync(w => w.WriteEventAsync(new ElsieSseEvent("x", EventName: "tick", Id: "1")));

        Assert.Equal("id: 1\nevent: tick\ndata: x\n\n", output);
    }

    [Fact]
    public async Task Heartbeat_is_a_comment()
    {
        var output = await WriteAsync(w => w.WriteHeartbeatAsync());

        Assert.Equal(": heartbeat\n\n", output);
    }

    [Fact]
    public async Task Retry_directive_is_written()
    {
        var output = await WriteAsync(w => w.WriteRetryAsync(3000));

        Assert.Equal("retry: 3000\n\n", output);
    }

    [Fact]
    public async Task Data_with_crlf_and_cr_line_endings_splits_into_data_lines()
    {
        var output = await WriteAsync(w => w.WriteEventAsync("a\r\nb\rc"));

        Assert.Equal("data: a\ndata: b\ndata: c\n\n", output);
    }

    [Fact]
    public async Task Invalid_field_values_are_rejected()
    {
        using var stream = new MemoryStream();
        var writer = new ElsieSseWriter(stream);
        await Assert.ThrowsAsync<ArgumentException>(() => writer.WriteEventAsync("x", id: "1\nid: 2"));
        await Assert.ThrowsAsync<ArgumentException>(() => writer.WriteEventAsync("x", id: "1\0"));
        await Assert.ThrowsAsync<ArgumentException>(() => writer.WriteEventAsync("x", eventName: "tick\r"));
        await Assert.ThrowsAsync<ArgumentException>(() => writer.WriteCommentAsync("hello\nworld"));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => writer.WriteEventAsync("x", retryMs: -1));
    }

    [Fact]
    public async Task Cancellation_stops_an_event_write()
    {
        var writer = new ElsieSseWriter(new BlockingWriteStream());
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(100));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            writer.WriteEventAsync("x", cancellationToken: cts.Token));
    }

    private sealed class BlockingWriteStream : Stream
    {
        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => throw new NotSupportedException();
        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override void Flush()
        {
        }

        public override Task FlushAsync(CancellationToken cancellationToken) => Task.CompletedTask;
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default) =>
            new(Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken));
    }

    [Fact]
    public void ServerSentEvents_sets_default_streaming_headers()
    {
        var result = ElsieResult.ServerSentEvents((_, _) => Task.CompletedTask);
        Assert.Equal("text/event-stream", result.ContentType);
        Assert.Equal("no-cache", result.Headers["Cache-Control"]);
        Assert.Equal("no", result.Headers["X-Accel-Buffering"]);
    }

    [Fact]
    public void Last_event_id_reads_header_then_query()
    {
        var fromHeader = new ElsieRequest(
            "GET",
            "/events",
            headers: new Dictionary<string, string> { ["Last-Event-ID"] = "42" });
        Assert.Equal("42", ElsieSse.GetLastEventId(fromHeader));

        var fromQuery = new ElsieRequest(
            "GET",
            "/events",
            query: new Dictionary<string, string> { ["lastEventId"] = "43" });
        Assert.Equal("43", ElsieSse.GetLastEventId(fromQuery));

        Assert.Null(ElsieSse.GetLastEventId(new ElsieRequest("GET", "/events")));
    }

    [Fact]
    public void Accepts_event_stream_matches_event_source()
    {
        Assert.True(ElsieSse.AcceptsEventStream(new ElsieRequest("GET", "/e")));
        Assert.True(ElsieSse.AcceptsEventStream(new ElsieRequest(
            "GET",
            "/e",
            headers: new Dictionary<string, string> { ["Accept"] = "text/event-stream" })));
        Assert.False(ElsieSse.AcceptsEventStream(new ElsieRequest(
            "GET",
            "/e",
            headers: new Dictionary<string, string> { ["Accept"] = "application/json" })));
    }
}
