using System.Buffers;
using System.Globalization;
using System.Net.Sockets;
using System.Text;

namespace Elsie.Web.Http;

internal static class Http1ResponseWriter
{
    private static readonly byte[] Crlf = "\r\n"u8.ToArray();

    public static ValueTask WriteAsync(
        Stream stream,
        ElsieHttpResponse response,
        string protocol,
        bool keepAlive,
        bool headRequest,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(stream);
        ArgumentNullException.ThrowIfNull(response);

        if (response.BodyWriter is not null || (response.EarlyHints.Count > 0 && response.WebSocketHandler is null))
        {
            return new ValueTask(WriteSlowAsync(stream, response, protocol, keepAlive, headRequest, cancellationToken));
        }

        var noBodyStatus = response.StatusCode is 204 or 304;
        ReadOnlyMemory<byte> body = default;
        var hasBody = false;
        if (!noBodyStatus && response.Body is { } memory)
        {
            body = memory;
            hasBody = body.Length > 0;
        }

        var contentLength = hasBody ? body.Length : 0;
        var builder = new ByteBuffer(512);
        try
        {
            AppendStatusLine(ref builder, protocol, response.StatusCode);
            var headers = response.Headers;
            var hasConnection = false;
            var hasContentLength = false;
            var hasContentType = false;
            var hasTransferEncoding = false;
            var hasDate = false;
            for (var i = 0; i < headers.EntryCount; i++)
            {
                var name = headers.EntryName(i);
                switch (name.Length)
                {
                    case 17 when !hasTransferEncoding && name.Equals("Transfer-Encoding", StringComparison.OrdinalIgnoreCase):
                        hasTransferEncoding = true;
                        break;
                    case 14 when !hasContentLength && name.Equals("Content-Length", StringComparison.OrdinalIgnoreCase):
                        hasContentLength = true;
                        break;
                    case 12 when !hasContentType && name.Equals("Content-Type", StringComparison.OrdinalIgnoreCase):
                        hasContentType = true;
                        break;
                    case 10 when name.Equals("Connection", StringComparison.OrdinalIgnoreCase):
                        hasConnection = true;
                        break;
                    case 4 when !hasDate && name.Equals("Date", StringComparison.OrdinalIgnoreCase):
                        hasDate = true;
                        break;
                }

                var valueCount = headers.EntryValueCount(i);
                for (var j = 0; j < valueCount; j++)
                {
                    AppendHeader(ref builder, name, headers.EntryValue(i, j));
                }
            }

            if (!hasDate)
            {
                AppendHeader(ref builder, "Date", FormatHttpDate(DateTimeOffset.UtcNow));
            }

            if (!string.IsNullOrEmpty(response.ContentType) && !hasContentType)
            {
                AppendHeader(ref builder, "Content-Type", response.ContentType!);
            }

            if (!hasConnection)
            {
                AppendHeader(ref builder, "Connection", keepAlive ? "keep-alive" : "close");
            }

            var appendContentLength = !noBodyStatus && !hasContentLength && !hasTransferEncoding;
            if (appendContentLength)
            {
                builder.AppendAscii("Content-Length: ");
                builder.AppendInt(contentLength);
                builder.AppendBytes(Crlf);
            }

            builder.AppendBytes(Crlf);

            const int combineThreshold = 8 * 1024;
            var combineBody = hasBody && !headRequest && contentLength <= combineThreshold;
            if (combineBody)
            {
                builder.AppendBytes(body.Span);
            }

            var headerWrite = stream.WriteAsync(builder.Written, cancellationToken);
            if (!headerWrite.IsCompletedSuccessfully)
            {
                return AwaitHeaderWriteAsync(
                    headerWrite,
                    builder,
                    stream,
                    body,
                    writeLargeBody: !headRequest && !noBodyStatus && hasBody && contentLength > combineThreshold,
                    cancellationToken);
            }

            headerWrite.GetAwaiter().GetResult();
        }
        catch
        {
            builder.Dispose();
            throw;
        }

        builder.Dispose();

        if (!headRequest && !noBodyStatus && hasBody && contentLength > 8 * 1024)
        {
            var bodyWrite = stream.WriteAsync(body, cancellationToken);
            if (!bodyWrite.IsCompletedSuccessfully)
            {
                return AwaitBodyAndFlushAsync(bodyWrite, stream, cancellationToken);
            }

            bodyWrite.GetAwaiter().GetResult();
        }

        if (stream is not NetworkStream)
        {
            var flush = stream.FlushAsync(cancellationToken);
            if (!flush.IsCompletedSuccessfully)
            {
                return AwaitFlushAsync(flush);
            }

            flush.GetAwaiter().GetResult();
        }

        return ValueTask.CompletedTask;
    }

    private static async ValueTask AwaitHeaderWriteAsync(
        ValueTask headerWrite,
        ByteBuffer builder,
        Stream stream,
        ReadOnlyMemory<byte> body,
        bool writeLargeBody,
        CancellationToken cancellationToken)
    {
        try
        {
            await headerWrite.ConfigureAwait(false);
        }
        catch
        {
            builder.Dispose();
            throw;
        }

        builder.Dispose();
        if (writeLargeBody)
        {
            await stream.WriteAsync(body, cancellationToken).ConfigureAwait(false);
        }

        if (stream is not NetworkStream)
        {
            await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    private static async ValueTask AwaitBodyAndFlushAsync(
        ValueTask bodyWrite,
        Stream stream,
        CancellationToken cancellationToken)
    {
        await bodyWrite.ConfigureAwait(false);
        if (stream is not NetworkStream)
        {
            await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    private static async ValueTask AwaitFlushAsync(Task flush) =>
        await flush.ConfigureAwait(false);

    private static async Task WriteSlowAsync(
        Stream stream,
        ElsieHttpResponse response,
        string protocol,
        bool keepAlive,
        bool headRequest,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(stream);
        ArgumentNullException.ThrowIfNull(response);

        if (response.EarlyHints.Count > 0 && response.WebSocketHandler is null)
        {
            await WriteEarlyHintsAsync(stream, response, cancellationToken).ConfigureAwait(false);
        }

        var noBodyStatus = response.StatusCode is 204 or 304;
        ReadOnlyMemory<byte> body = default;
        var hasBody = false;
        var streamBodyWriter = false;

        if (noBodyStatus)
        {
            hasBody = false;
        }
        else if (response.Body is { } memory)
        {
            body = memory;
            hasBody = body.Length > 0;
        }
        else if (response.BodyWriter is not null && !headRequest)
        {
            if (response.Headers.TryGetValues("Content-Length", out _))
            {
                streamBodyWriter = true;
            }
            else
            {
                await using var ms = new MemoryStream();
                await response.BodyWriter(ms, cancellationToken).ConfigureAwait(false);
                if (ms.Length > 0)
                {
                    body = ms.ToArray();
                    hasBody = true;
                }
            }
        }

        var contentLength = hasBody ? body.Length : 0;

        var builder = new ByteBuffer(512);
        try
        {
            AppendStatusLine(ref builder, protocol, response.StatusCode);
            var headers = response.Headers;
            var hasConnection = false;
            var hasContentLength = false;
            var hasContentType = false;
            var hasTransferEncoding = false;
            var hasDate = false;
            for (var i = 0; i < headers.EntryCount; i++)
            {
                var name = headers.EntryName(i);
                switch (name.Length)
                {
                    case 17 when !hasTransferEncoding && name.Equals("Transfer-Encoding", StringComparison.OrdinalIgnoreCase):
                        hasTransferEncoding = true;
                        break;
                    case 14 when !hasContentLength && name.Equals("Content-Length", StringComparison.OrdinalIgnoreCase):
                        hasContentLength = true;
                        break;
                    case 12 when !hasContentType && name.Equals("Content-Type", StringComparison.OrdinalIgnoreCase):
                        hasContentType = true;
                        break;
                    case 10 when name.Equals("Connection", StringComparison.OrdinalIgnoreCase):
                        hasConnection = true;
                        break;
                    case 4 when !hasDate && name.Equals("Date", StringComparison.OrdinalIgnoreCase):
                        hasDate = true;
                        break;
                }

                var valueCount = headers.EntryValueCount(i);
                for (var j = 0; j < valueCount; j++)
                {
                    AppendHeader(ref builder, name, headers.EntryValue(i, j));
                }
            }

            if (!hasDate)
            {
                AppendHeader(ref builder, "Date", FormatHttpDate(DateTimeOffset.UtcNow));
            }

            if (!string.IsNullOrEmpty(response.ContentType) && !hasContentType)
            {
                AppendHeader(ref builder, "Content-Type", response.ContentType!);
            }

            if (!hasConnection)
            {
                AppendHeader(ref builder, "Connection", keepAlive ? "keep-alive" : "close");
            }

            var appendContentLength = !noBodyStatus && !hasContentLength && !hasTransferEncoding &&
                !streamBodyWriter;
            if (appendContentLength)
            {
                builder.AppendAscii("Content-Length: ");
                builder.AppendInt(contentLength);
                builder.AppendBytes(Crlf);
            }

            builder.AppendBytes(Crlf);

            // Small buffered bodies ride in the same write as the headers, avoiding a second
            // syscall and avoiding the TCP fragmentation of one write per header.
            const int combineThreshold = 8 * 1024;
            var combineBody = hasBody && !headRequest && !streamBodyWriter && contentLength <= combineThreshold;
            if (combineBody)
            {
                builder.AppendBytes(body.Span);
            }

            await stream.WriteAsync(builder.Written, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            builder.Dispose();
        }

        if (!headRequest && !noBodyStatus)
        {
            if (streamBodyWriter && response.BodyWriter is not null)
            {
                await response.BodyWriter(stream, cancellationToken).ConfigureAwait(false);
            }
            else if (hasBody && contentLength > 8 * 1024)
            {
                await stream.WriteAsync(body, cancellationToken).ConfigureAwait(false);
            }
        }

        if (stream is not NetworkStream)
        {
            await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>Writes <c>103 Early Hints</c> (RFC 9118) with each pending Link before the final
    /// response, when the handler called <see cref="ElsieContext.SendEarlyHints"/>.</summary>
    private static async Task WriteEarlyHintsAsync(
        Stream stream,
        ElsieHttpResponse response,
        CancellationToken cancellationToken)
    {
        if (response.EarlyHints.Count == 0 || response.WebSocketHandler is not null)
        {
            return; // no hints, or an upgrade — skip
        }

        var builder = new ByteBuffer(256);
        try
        {
            foreach (var link in response.EarlyHints)
            {
                builder.AppendAscii("HTTP/1.1 103 Early Hints\r\n");
                AppendHeader(ref builder, "Link", link);
                builder.AppendBytes(Crlf);
            }

            await stream.WriteAsync(builder.Written, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            builder.Dispose();
        }

        if (stream is not NetworkStream)
        {
            await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>Write a streaming body with chunked transfer encoding (SSE, etc.).</summary>
    public static async Task WriteChunkedAsync(
        Stream stream,
        ElsieHttpResponse response,
        string protocol,
        bool keepAlive,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(stream);
        ArgumentNullException.ThrowIfNull(response);
        if (response.BodyWriter is null)
        {
            await WriteAsync(stream, response, protocol, keepAlive, headRequest: false, cancellationToken)
                .ConfigureAwait(false);
            return;
        }

        var hasDate = false;
        var builder = new ByteBuffer(512);
        try
        {
            AppendStatusLine(ref builder, protocol, response.StatusCode);
            foreach (var (name, values) in response.Headers)
            {
                if (name.Equals("Content-Length", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (name.Equals("Date", StringComparison.OrdinalIgnoreCase))
                {
                    hasDate = true;
                }

                foreach (var value in values)
                {
                    AppendHeader(ref builder, name, value);
                }
            }

            if (!hasDate)
            {
                AppendHeader(ref builder, "Date", FormatHttpDate(DateTimeOffset.UtcNow));
            }

            if (!string.IsNullOrEmpty(response.ContentType))
            {
                AppendHeader(ref builder, "Content-Type", response.ContentType!);
            }

            AppendHeader(ref builder, "Transfer-Encoding", "chunked");
            AppendHeader(ref builder, "Connection", keepAlive ? "keep-alive" : "close");
            builder.AppendBytes(Crlf);

            await stream.WriteAsync(builder.Written, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            builder.Dispose();
        }

        await using var chunked = new ChunkedWriteStream(stream);
        await response.BodyWriter(chunked, cancellationToken).ConfigureAwait(false);
        await chunked.CompleteAsync(cancellationToken).ConfigureAwait(false);
        if (stream is not NetworkStream)
        {
            await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    private static void AppendStatusLine(ref ByteBuffer builder, string protocol, int statusCode)
    {
        builder.AppendAscii(protocol);
        builder.AppendByte((byte)' ');
        builder.AppendInt(statusCode);
        builder.AppendByte((byte)' ');
        builder.AppendAscii(HttpReasonPhrases.Get(statusCode));
        builder.AppendBytes(Crlf);
    }

    private static void AppendHeader(ref ByteBuffer builder, string name, string value)
    {
        builder.AppendAscii(name);
        builder.AppendBytes(": "u8);
        builder.AppendUtf8(value);
        builder.AppendBytes(Crlf);
    }

    private static string FormatHttpDate(DateTimeOffset dto) =>
        dto.UtcDateTime.ToString("r", CultureInfo.InvariantCulture);

    private sealed class ChunkedWriteStream : Stream
    {
        private readonly Stream _inner;
        private bool _completed;

        public ChunkedWriteStream(Stream inner) => _inner = inner;

        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => throw new NotSupportedException();
        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override void Flush() => _inner.Flush();
        public override Task FlushAsync(CancellationToken cancellationToken) =>
            _inner.FlushAsync(cancellationToken);

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count)
        {
            if (count == 0 || _completed)
            {
                return;
            }

            Span<byte> sizeLine = stackalloc byte[16];
            var len = FormatChunkSize(count, sizeLine);
            _inner.Write(sizeLine[..len]);
            _inner.Write(buffer, offset, count);
            _inner.Write(Crlf, 0, Crlf.Length);
        }

        public override async ValueTask WriteAsync(
            ReadOnlyMemory<byte> buffer,
            CancellationToken cancellationToken = default)
        {
            if (buffer.Length == 0 || _completed)
            {
                return;
            }

            var sizeLine = new byte[16];
            var len = FormatChunkSize(buffer.Length, sizeLine);
            await _inner.WriteAsync(sizeLine.AsMemory(0, len), cancellationToken).ConfigureAwait(false);
            await _inner.WriteAsync(buffer, cancellationToken).ConfigureAwait(false);
            await _inner.WriteAsync(Crlf, cancellationToken).ConfigureAwait(false);
        }

        public async Task CompleteAsync(CancellationToken cancellationToken)
        {
            if (_completed)
            {
                return;
            }

            _completed = true;
            await _inner.WriteAsync("0\r\n\r\n"u8.ToArray(), cancellationToken).ConfigureAwait(false);
        }

        private static int FormatChunkSize(int value, Span<byte> destination)
        {
            var hex = value.ToString("X", CultureInfo.InvariantCulture);
            var written = Encoding.ASCII.GetBytes(hex, destination);
            destination[written++] = (byte)'\r';
            destination[written++] = (byte)'\n';
            return written;
        }
    }

    /// <summary>Small pooled response-header builder; avoids per-header string/byte[] allocations.</summary>
    private struct ByteBuffer
    {
        private byte[]? _buffer;
        private int _length;

        public ByteBuffer(int initialCapacity)
        {
            _buffer = ArrayPool<byte>.Shared.Rent(initialCapacity);
            _length = 0;
        }

        public ReadOnlyMemory<byte> Written => _buffer.AsMemory(0, _length);

        public void AppendByte(byte value)
        {
            Ensure(1);
            _buffer![_length++] = value;
        }

        public void AppendBytes(ReadOnlySpan<byte> bytes)
        {
            if (bytes.IsEmpty)
            {
                return;
            }

            Ensure(bytes.Length);
            bytes.CopyTo(_buffer.AsSpan(_length));
            _length += bytes.Length;
        }

        public void AppendAscii(string value)
        {
            if (value.Length == 0)
            {
                return;
            }

            Ensure(value.Length);
            _length += Encoding.ASCII.GetBytes(value, 0, value.Length, _buffer!, _length);
        }

        public void AppendUtf8(string value)
        {
            if (value.Length == 0)
            {
                return;
            }

            Ensure(Encoding.UTF8.GetMaxByteCount(value.Length));
            _length += Encoding.UTF8.GetBytes(value, 0, value.Length, _buffer!, _length);
        }

        public void AppendInt(int value)
        {
            Ensure(11);
            if (value == 0)
            {
                _buffer![_length++] = (byte)'0';
                return;
            }

            var negative = value < 0;
            var unsigned = negative ? (uint)-value : (uint)value;
            Span<byte> digits = stackalloc byte[10];
            var count = 0;
            while (unsigned > 0)
            {
                digits[count++] = (byte)('0' + (unsigned % 10));
                unsigned /= 10;
            }

            if (negative)
            {
                _buffer![_length++] = (byte)'-';
            }

            for (var i = count - 1; i >= 0; i--)
            {
                _buffer![_length++] = digits[i];
            }
        }

        private void Ensure(int extra)
        {
            var required = _length + extra;
            if (required <= _buffer!.Length)
            {
                return;
            }

            var newSize = Math.Max(required, _buffer.Length * 2);
            var next = ArrayPool<byte>.Shared.Rent(newSize);
            _buffer.AsSpan(0, _length).CopyTo(next);
            ArrayPool<byte>.Shared.Return(_buffer);
            _buffer = next;
        }

        public void Dispose()
        {
            if (_buffer is not null)
            {
                ArrayPool<byte>.Shared.Return(_buffer);
                _buffer = null;
                _length = 0;
            }
        }
    }
}
