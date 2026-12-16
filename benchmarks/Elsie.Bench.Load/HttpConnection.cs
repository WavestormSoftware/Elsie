using System.Net.Sockets;
using System.Text;

namespace Elsie.Bench.Load;

/// <summary>Minimal HTTP/1.1 keep-alive connection used by the load generator.</summary>
internal sealed class HttpConnection : IAsyncDisposable
{
    private const int BufferSize = 64 * 1024;
    private readonly byte[] _buffer = new byte[BufferSize];
    private readonly byte[] _chunkBody = new byte[4096];
    private int _pos;
    private int _len;
    private Socket? _socket;

    public bool Closed { get; private set; }

    public static async ValueTask<HttpConnection> ConnectAsync(string host, int port, CancellationToken ct)
    {
        var conn = new HttpConnection();
        await conn.ConnectCoreAsync(host, port, ct).ConfigureAwait(false);
        return conn;
    }

    public async ValueTask ReconnectAsync(string host, int port, CancellationToken ct)
    {
        DisposeSocket();
        await ConnectCoreAsync(host, port, ct).ConfigureAwait(false);
    }

    private async ValueTask ConnectCoreAsync(string host, int port, CancellationToken ct)
    {
        var socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp)
        {
            NoDelay = true
        };
        try
        {
            await socket.ConnectAsync(host, port, ct).ConfigureAwait(false);
        }
        catch
        {
            socket.Dispose();
            throw;
        }

        _socket = socket;
        _pos = 0;
        _len = 0;
        Closed = false;
    }

    public async ValueTask<ResponseCheck> SendAndValidateAsync(
        ReadOnlyMemory<byte> request,
        BenchCase c,
        CancellationToken ct)
    {
        var socket = _socket ?? throw new InvalidOperationException("Connection is not open.");
        var offset = 0;
        while (offset < request.Length)
        {
            var sent = await socket.SendAsync(request[offset..], SocketFlags.None, ct).ConfigureAwait(false);
            if (sent <= 0)
            {
                throw new ConnectionClosedException("EOF");
            }

            offset += sent;
        }

        return await ReadResponseAsync(c, ct).ConfigureAwait(false);
    }

    private async ValueTask<ResponseCheck> ReadResponseAsync(BenchCase c, CancellationToken ct)
    {
        int headerLen;
        while (true)
        {
            var span = _buffer.AsSpan(_pos, _len - _pos);
            var idx = span.IndexOf("\r\n\r\n"u8);
            if (idx >= 0)
            {
                headerLen = idx;
                break;
            }

            if (_len - _pos >= BufferSize)
            {
                return ResponseCheck.Fail("Response header block exceeds buffer.");
            }

            var n = await FillAsync(ct).ConfigureAwait(false);
            if (n <= 0)
            {
                throw new ConnectionClosedException("EOF");
            }
        }

        var headerStart = _pos;
        var headerEnd = _pos + headerLen;
        var closeAfter = false;
        var chunked = false;
        var contentLength = -1;
        var headerOk = false;
        var cookieOk = false;

        var lineEnd = FindCrlf(headerStart, headerEnd);
        var firstLine = lineEnd < 0
            ? _buffer.AsSpan(headerStart, headerEnd - headerStart)
            : _buffer.AsSpan(headerStart, lineEnd - headerStart);
        var space = firstLine.IndexOf((byte)' ');
        if (space < 0 || space + 4 > firstLine.Length)
        {
            return ResponseCheck.Fail("Malformed response status line.");
        }

        var status = ParseStatus(firstLine[(space + 1)..]);
        if (status != c.ExpectedStatus)
        {
            return ResponseCheck.Fail($"Status {status}, expected {c.ExpectedStatus}.");
        }

        var cursor = lineEnd < 0 ? headerEnd : lineEnd + 2;
        while (cursor < headerEnd)
        {
            var end = FindCrlf(cursor, headerEnd);
            if (end < 0)
            {
                end = headerEnd;
            }

            var line = _buffer.AsSpan(cursor, end - cursor);
            if (line.Length > 0)
            {
                var colon = line.IndexOf((byte)':');
                if (colon <= 0)
                {
                    return ResponseCheck.Fail("Malformed response header.");
                }

                var name = TrimAscii(line[..colon]);
                var value = TrimAscii(line[(colon + 1)..]);

                if (EqualsAsciiIgnoreCase(name, "Content-Length"u8))
                {
                    if (!TryParseInt(value, out contentLength) || contentLength < 0)
                    {
                        return ResponseCheck.Fail("Invalid Content-Length in response.");
                    }
                }
                else if (EqualsAsciiIgnoreCase(name, "Transfer-Encoding"u8))
                {
                    chunked = ContainsAsciiIgnoreCase(value, "chunked"u8);
                }
                else if (EqualsAsciiIgnoreCase(name, "Connection"u8))
                {
                    closeAfter = ContainsAsciiIgnoreCase(value, "close"u8);
                }
                else if (EqualsAsciiIgnoreCase(name, "X-Benchmark"u8))
                {
                    headerOk = value.SequenceEqual("elsie"u8);
                }
                else if (EqualsAsciiIgnoreCase(name, "Set-Cookie"u8))
                {
                    var hasName = ContainsAsciiIgnoreCase(value, "bench=1"u8);
                    var hasPath = ContainsAsciiIgnoreCase(value, "path=/"u8);
                    if (hasName && hasPath)
                    {
                        cookieOk = true;
                    }
                }
            }

            cursor = end + 2;
        }

        if (c.CheckHeaderCookie && (!headerOk || !cookieOk))
        {
            return ResponseCheck.Fail("X-Benchmark or Set-Cookie response header does not match the contract.");
        }

        _pos = headerEnd + 4;

        byte[]? chunkedBody = null;
        if (chunked)
        {
            var chunkResult = await ReadChunkedBodyAsync(ct).ConfigureAwait(false);
            if (chunkResult.Error is not null)
            {
                return ResponseCheck.Fail(chunkResult.Error);
            }

            chunkedBody = chunkResult.Body;
        }
        else if (contentLength > 0)
        {
            await EnsureAsync(contentLength, ct).ConfigureAwait(false);
            var body = _buffer.AsSpan(_pos, contentLength);
            if (!body.SequenceEqual(c.ExpectedBody))
            {
                return ResponseCheck.Fail("Response body does not match the shared contract.");
            }

            _pos += contentLength;
        }
        else if (contentLength == 0 || (contentLength < 0 && !chunked))
        {
            if (c.ExpectedBody.Length != 0)
            {
                return ResponseCheck.Fail("Empty response body.");
            }
        }

        if (chunkedBody is not null && !chunkedBody.AsSpan().SequenceEqual(c.ExpectedBody))
        {
            return ResponseCheck.Fail("Chunked response body does not match the shared contract.");
        }

        if (_pos == _len)
        {
            _pos = 0;
            _len = 0;
        }

        if (closeAfter)
        {
            Closed = true;
        }

        return ResponseCheck.Ok();
    }

    private async ValueTask<(byte[]? Body, string? Error)> ReadChunkedBodyAsync(CancellationToken ct)
    {
        var written = 0;
        while (true)
        {
            var line = await ReadLineAsync(ct).ConfigureAwait(false);
            if (line.Error is not null)
            {
                return (null, line.Error);
            }

            if (!TryParseHex(line.Data, out var size))
            {
                return (null, "Invalid chunk size.");
            }

            if (size == 0)
            {
                // Consume trailer section through the terminating empty line.
                while (true)
                {
                    var trailer = await ReadLineAsync(ct).ConfigureAwait(false);
                    if (trailer.Error is not null)
                    {
                        return (null, trailer.Error);
                    }

                    if (trailer.Data.Length == 0)
                    {
                        return (_chunkBody.AsSpan(0, written).ToArray(), null);
                    }
                }
            }

            if (size > _chunkBody.Length - written)
            {
                return (null, "Chunked response body too large for benchmark buffer.");
            }

            await EnsureAsync(size, ct).ConfigureAwait(false);
            _buffer.AsSpan(_pos, size).CopyTo(_chunkBody.AsSpan(written));
            _pos += size;
            written += size;

            await EnsureAsync(2, ct).ConfigureAwait(false);
            if (_buffer[_pos] != (byte)'\r' || _buffer[_pos + 1] != (byte)'\n')
            {
                return (null, "Malformed chunk terminator.");
            }

            _pos += 2;
        }
    }

    private async ValueTask<(byte[] Data, string? Error)> ReadLineAsync(CancellationToken ct)
    {
        while (true)
        {
            var span = _buffer.AsSpan(_pos, _len - _pos);
            var idx = span.IndexOf("\r\n"u8);
            if (idx >= 0)
            {
                var data = span[..idx].ToArray();
                _pos += idx + 2;
                if (_pos == _len)
                {
                    _pos = 0;
                    _len = 0;
                }

                return (data, null);
            }

            if (_len - _pos >= BufferSize)
            {
                return (Array.Empty<byte>(), "Response line exceeds buffer.");
            }

            var n = await FillAsync(ct).ConfigureAwait(false);
            if (n <= 0)
            {
                throw new ConnectionClosedException("EOF");
            }
        }
    }

    private async ValueTask EnsureAsync(int needed, CancellationToken ct)
    {
        while (_len - _pos < needed)
        {
            var n = await FillAsync(ct).ConfigureAwait(false);
            if (n <= 0)
            {
                throw new ConnectionClosedException("EOF");
            }
        }
    }

    private async ValueTask<int> FillAsync(CancellationToken ct)
    {
        if (_pos > 0)
        {
            var remaining = _len - _pos;
            if (remaining > 0)
            {
                Buffer.BlockCopy(_buffer, _pos, _buffer, 0, remaining);
            }

            _pos = 0;
            _len = remaining;
        }

        if (_len >= BufferSize)
        {
            return 0;
        }

        var socket = _socket ?? throw new ConnectionClosedException("EOF");
        var n = await socket.ReceiveAsync(_buffer.AsMemory(_len, BufferSize - _len), SocketFlags.None, ct)
            .ConfigureAwait(false);
        _len += n;
        return n;
    }

    private int FindCrlf(int start, int end)
    {
        for (var i = start; i < end - 1; i++)
        {
            if (_buffer[i] == (byte)'\r' && _buffer[i + 1] == (byte)'\n')
            {
                return i;
            }
        }

        return -1;
    }

    private static int ParseStatus(ReadOnlySpan<byte> span)
    {
        var value = 0;
        for (var i = 0; i < 3 && i < span.Length; i++)
        {
            var b = span[i];
            if (b < (byte)'0' || b > (byte)'9')
            {
                return -1;
            }

            value = value * 10 + (b - (byte)'0');
        }

        return value;
    }

    private static bool TryParseInt(ReadOnlySpan<byte> span, out int value)
    {
        value = 0;
        if (span.Length == 0)
        {
            return false;
        }

        foreach (var b in span)
        {
            if (b < (byte)'0' || b > (byte)'9')
            {
                return false;
            }

            value = checked(value * 10 + (b - (byte)'0'));
        }

        return true;
    }

    private static bool TryParseHex(ReadOnlySpan<byte> span, out int value)
    {
        value = 0;
        if (span.Length == 0)
        {
            return false;
        }

        foreach (var b in span)
        {
            if (b == (byte)';')
            {
                break;
            }

            int digit;
            if (b >= (byte)'0' && b <= (byte)'9')
            {
                digit = b - (byte)'0';
            }
            else if (b >= (byte)'a' && b <= (byte)'f')
            {
                digit = b - (byte)'a' + 10;
            }
            else if (b >= (byte)'A' && b <= (byte)'F')
            {
                digit = b - (byte)'A' + 10;
            }
            else
            {
                return false;
            }

            value = value * 16 + digit;
        }

        return true;
    }

    private static ReadOnlySpan<byte> TrimAscii(ReadOnlySpan<byte> span)
    {
        var start = 0;
        var end = span.Length;
        while (start < end && (span[start] == (byte)' ' || span[start] == (byte)'\t'))
        {
            start++;
        }

        while (end > start && (span[end - 1] == (byte)' ' || span[end - 1] == (byte)'\t'))
        {
            end--;
        }

        return span[start..end];
    }

    private static bool EqualsAsciiIgnoreCase(ReadOnlySpan<byte> left, ReadOnlySpan<byte> right)
    {
        if (left.Length != right.Length)
        {
            return false;
        }

        for (var i = 0; i < left.Length; i++)
        {
            if (ToLowerAscii(left[i]) != ToLowerAscii(right[i]))
            {
                return false;
            }
        }

        return true;
    }

    private static bool ContainsAsciiIgnoreCase(ReadOnlySpan<byte> haystack, ReadOnlySpan<byte> needle)
    {
        if (needle.Length == 0)
        {
            return true;
        }

        for (var i = 0; i <= haystack.Length - needle.Length; i++)
        {
            var match = true;
            for (var j = 0; j < needle.Length; j++)
            {
                if (ToLowerAscii(haystack[i + j]) != ToLowerAscii(needle[j]))
                {
                    match = false;
                    break;
                }
            }

            if (match)
            {
                return true;
            }
        }

        return false;
    }

    private static byte ToLowerAscii(byte b) =>
        b >= (byte)'A' && b <= (byte)'Z' ? (byte)(b + ('a' - 'A')) : b;

    private void DisposeSocket()
    {
        try
        {
            _socket?.Dispose();
        }
        catch
        {
            // ignore
        }

        _socket = null;
    }

    public ValueTask DisposeAsync()
    {
        DisposeSocket();
        Closed = true;
        return ValueTask.CompletedTask;
    }
}

internal readonly record struct ResponseCheck(bool Valid, string? Error)
{
    public static ResponseCheck Ok() => new(true, null);
    public static ResponseCheck Fail(string error) => new(false, error);
}

internal sealed class ConnectionClosedException : Exception
{
    public ConnectionClosedException(string message) : base(message) { }
}
