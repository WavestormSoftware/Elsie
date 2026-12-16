using System.Globalization;
using System.Text;

namespace Elsie.Web.Http;

/// <summary>Reads one HTTP/1.x request from a duplex stream (supports leftover buffer for keep-alive).</summary>
internal sealed class Http1RequestReader
{
    private static readonly IReadOnlyDictionary<string, IReadOnlyList<string>> EmptyQueryValues =
        new Dictionary<string, IReadOnlyList<string>>(0, StringComparer.OrdinalIgnoreCase);

    private readonly Stream _stream;
    private readonly int _maxRequestLineLength;
    private readonly int _maxHeaderBytes;
    private readonly long _maxBodyBytes;
    private readonly bool _send100Continue;
    private readonly TimeSpan _bodyIdleTimeout;
    private readonly Http1ConnectionBuffer _input;
    private byte[] _headerScratch;
    private int _pendingHeaderBytes;
    private bool _continuePending;

    public Http1RequestReader(
        Stream stream,
        int maxRequestLineLength = 8 * 1024,
        int maxHeaderBytes = 32 * 1024,
        long maxBodyBytes = 10 * 1024 * 1024,
        bool send100Continue = true,
        TimeSpan? requestBodyIdleTimeout = null)
    {
        _stream = stream ?? throw new ArgumentNullException(nameof(stream));
        _maxRequestLineLength = maxRequestLineLength;
        _maxHeaderBytes = maxHeaderBytes;
        _maxBodyBytes = maxBodyBytes > 0 ? maxBodyBytes : 10 * 1024 * 1024;
        _send100Continue = send100Continue;
        _bodyIdleTimeout = requestBodyIdleTimeout is { } t && t > TimeSpan.Zero
            ? t
            : Timeout.InfiniteTimeSpan;
        _input = new Http1ConnectionBuffer(stream, capacity: 16 * 1024, _bodyIdleTimeout);
        _headerScratch = new byte[Math.Clamp(maxHeaderBytes, 1024, 16 * 1024)];
    }

    public void DisposeBuffer() => _input.Dispose();

    public async Task<ParsedHttpRequest?> ReadAsync(CancellationToken cancellationToken) =>
        await ReadAsyncValueTask(cancellationToken).ConfigureAwait(false);

    public async ValueTask<ParsedHttpRequest?> ReadAsyncValueTask(CancellationToken cancellationToken)
    {
        while (true)
        {
            if (TryReadBuffered(out var request))
            {
                if (ConsumeContinuePending())
                {
                    await _stream.WriteAsync("HTTP/1.1 100 Continue\r\n\r\n"u8.ToArray(), cancellationToken)
                        .ConfigureAwait(false);
                    await _stream.FlushAsync(cancellationToken).ConfigureAwait(false);
                }

                return request;
            }

            var pending = _stream.ReadAsync(_input.FillDestination(), cancellationToken);
            int read;
            if (pending.IsCompletedSuccessfully)
            {
                read = pending.Result;
                _input.CompleteFill(read);
            }
            else
            {
                read = await pending.ConfigureAwait(false);
                _input.CompleteFill(read);
            }

            if (read == 0)
            {
                if (!HasPartialRequest)
                {
                    return null; // EOF before any bytes
                }

                throw new InvalidOperationException("Unexpected EOF in headers.");
            }
        }
    }

    /// <summary>Try to parse one request from already buffered bytes without starting an async state machine.</summary>
    public bool TryReadBuffered(out ParsedHttpRequest? request)
    {
        request = null;
        if (_input.Count == 0)
        {
            return false;
        }

        var available = _input.AvailableSpan;
        if (available.IsEmpty)
        {
            _input.ClearAvailable();
            return false;
        }

        var oldWritten = _pendingHeaderBytes;
        if (oldWritten == 0)
        {
            var direct = available.IndexOf("\r\n\r\n"u8);
            if (direct >= 0)
            {
                var directLength = direct + 4;
                if (directLength > _maxHeaderBytes)
                {
                    throw new InvalidOperationException("Request headers too large.");
                }

                var block = available[..directLength];
                _input.Advance(directLength);
                request = ParseHeaderBlock(block);
                return true;
            }

            if (available.Length > _maxHeaderBytes)
            {
                throw new InvalidOperationException("Request headers too large.");
            }
        }

        var newLength = oldWritten + available.Length;
        if (newLength > _headerScratch.Length)
        {
            Array.Resize(ref _headerScratch, Math.Max(newLength, _headerScratch.Length * 2));
        }

        available.CopyTo(_headerScratch.AsSpan(oldWritten));
        _pendingHeaderBytes = newLength;

        var searchStart = Math.Max(0, oldWritten - 3);
        var relative = _headerScratch.AsSpan(searchStart, newLength - searchStart).IndexOf("\r\n\r\n"u8);
        if (relative >= 0)
        {
            var blockLength = searchStart + relative + 4;
            if (blockLength > _maxHeaderBytes)
            {
                throw new InvalidOperationException("Request headers too large.");
            }

            _input.Advance(blockLength - oldWritten);
            _pendingHeaderBytes = 0;
            request = ParseHeaderBlock(_headerScratch.AsSpan(0, blockLength));
            return true;
        }

        if (newLength > _maxHeaderBytes)
        {
            throw new InvalidOperationException("Request headers too large.");
        }

        _input.ClearAvailable();
        return false;
    }

    public Memory<byte> FillDestination() => _input.FillDestination();

    public void CompleteFill(int count) => _input.CompleteFill(count);

    public bool HasPartialRequest => _pendingHeaderBytes > 0;

    public bool ConsumeContinuePending()
    {
        if (!_continuePending)
        {
            return false;
        }

        _continuePending = false;
        return true;
    }

    private ParsedHttpRequest ParseHeaderBlock(ReadOnlySpan<byte> block)
    {
        var lineEnd = block.IndexOf("\r\n"u8);
        var requestLine = lineEnd >= 0 ? block[..lineEnd] : block;
        if (requestLine.IsEmpty)
        {
            throw new InvalidOperationException("Empty request line.");
        }

        if (requestLine.Length > _maxRequestLineLength)
        {
            throw new InvalidOperationException("Request line too long.");
        }

        var firstSpace = requestLine.IndexOf((byte)' ');
        if (firstSpace <= 0)
        {
            throw new InvalidOperationException("Malformed request line.");
        }

        var rest = requestLine[(firstSpace + 1)..];
        var secondSpace = rest.IndexOf((byte)' ');
        if (secondSpace <= 0 || secondSpace == rest.Length - 1 || rest[(secondSpace + 1)..].IndexOf((byte)' ') >= 0)
        {
            throw new InvalidOperationException("Malformed request line.");
        }

        var methodSpan = requestLine[..firstSpace];
        var targetSpan = rest[..secondSpace];
        var protocolSpan = rest[(secondSpace + 1)..];

        if (protocolSpan.Length < 7 || !protocolSpan[..7].SequenceEqual("HTTP/1."u8))
        {
            throw new InvalidOperationException($"Unsupported protocol '{Encoding.ASCII.GetString(protocolSpan)}'.");
        }

        var method = InternMethod(methodSpan);
        var protocol = protocolSpan.SequenceEqual("HTTP/1.1"u8)
            ? "HTTP/1.1"
            : protocolSpan.SequenceEqual("HTTP/1.0"u8)
                ? "HTTP/1.0"
                : Encoding.ASCII.GetString(protocolSpan);

        var (path, queryString, queryValues, isAbsoluteForm) = SplitTarget(targetSpan);

        var headerStart = lineEnd >= 0 ? lineEnd + 2 : block.Length;
        var cursor = headerStart;
        var headers = new ParsedHeaderCollection();
        while (cursor < block.Length)
        {
            var end = block[cursor..].IndexOf("\r\n"u8);
            var lineEndAbs = end >= 0 ? cursor + end : block.Length;
            var line = block[cursor..lineEndAbs];
            cursor = lineEndAbs + 2;
            if (line.Length == 0)
            {
                break;
            }

            var colon = line.IndexOf((byte)':');
            if (colon <= 0)
            {
                throw new InvalidOperationException("Malformed header line.");
            }

            var name = InternHeaderName(TrimAscii(line[..colon]));
            var value = InternHeaderValue(TrimAscii(line[(colon + 1)..]));
            headers.Add(name, value);
        }

        // RFC 7230 §5.4: HTTP/1.1 requests require exactly one Host header unless the
        // request-target is absolute-form (the target itself carries the host). A missing,
        // empty/whitespace, or duplicate Host header is a 400 — the server MUST NOT guess.
        if (protocol.StartsWith("HTTP/1.1", StringComparison.Ordinal))
        {
            var hostCount = headers.CountOf("Host");
            var hasHost = hostCount > 0;
            if (hasHost && headers.TryGetFirst("Host", out var hostValue) && string.IsNullOrWhiteSpace(hostValue))
            {
                throw new InvalidOperationException("Empty Host header.");
            }

            if (!hasHost && !isAbsoluteForm)
            {
                throw new InvalidOperationException("Missing Host header.");
            }

            if (hostCount > 1)
            {
                throw new InvalidOperationException("Duplicate Host header.");
            }
        }

        var hasContentLength = headers.TryGetFirst("Content-Length", out var clFirst);
        var hasTransferEncoding = headers.TryGetFirst("Transfer-Encoding", out var teFirst);

        // Request smuggling: never accept both framing headers.
        if (hasContentLength && hasTransferEncoding)
        {
            throw new InvalidOperationException(
                "Request smuggling attempt: both Content-Length and Transfer-Encoding.");
        }

        long? contentLength = null;
        if (hasContentLength)
        {
            contentLength = headers.CountOf("Content-Length") > 1
                ? ParseContentLength(headers.GetValues("Content-Length"))
                : ParseContentLengthValue(clFirst!);
        }

        var chunked = false;
        if (hasTransferEncoding)
        {
            chunked = headers.CountOf("Transfer-Encoding") > 1
                ? IsChunkedOnly(headers.GetValues("Transfer-Encoding"))
                : IsChunkedOnly(teFirst!);
        }

        var contentType = headers.TryGetFirst("Content-Type", out var ct) ? ct : null;
        var keepAlive = IsKeepAlive(protocol, headers);

        // RFC 9110 §10.1.1: only 100-continue is supported; any other expectation gets 417.
        var expectation = ClassifyExpectation(headers);
        if (expectation.Unsupported is { Length: > 0 } unsupported)
        {
            throw new ElsieExpectationFailedException($"Unsupported Expect value '{unsupported}'.");
        }

        var expectsBody = contentLength is > 0 || chunked;
        if (_send100Continue && expectsBody && expectation.Continue)
        {
            _continuePending = true;
        }

        Stream body;
        if (contentLength is > 0)
        {
            body = CreateContentLengthBody(contentLength.Value);
        }
        else if (chunked)
        {
            body = new ChunkedReadStream(
                _input,
                _maxBodyBytes,
                _maxRequestLineLength,
                maxTrailerBytes: _maxHeaderBytes);
            contentLength = null;
        }
        else
        {
            body = Stream.Null;
        }

        return new ParsedHttpRequest
        {
            Method = method,
            Path = path,
            QueryString = queryString,
            QueryValues = queryValues,
            Protocol = protocol,
            Headers = headers,
            Body = body,
            ContentLength = contentLength,
            ContentType = contentType,
            KeepAlive = keepAlive
        };
    }

    private static string InternMethod(ReadOnlySpan<byte> value)
    {
        if (value.Length == 3 && value.SequenceEqual("GET"u8))
        {
            return "GET";
        }

        if (value.Length == 4 && value.SequenceEqual("POST"u8))
        {
            return "POST";
        }

        if (value.Length == 4 && value.SequenceEqual("HEAD"u8))
        {
            return "HEAD";
        }

        if (value.Length == 3 && value.SequenceEqual("PUT"u8))
        {
            return "PUT";
        }

        if (value.Length == 6 && value.SequenceEqual("DELETE"u8))
        {
            return "DELETE";
        }

        if (value.Length == 5 && value.SequenceEqual("PATCH"u8))
        {
            return "PATCH";
        }

        if (value.Length == 7 && value.SequenceEqual("OPTIONS"u8))
        {
            return "OPTIONS";
        }

        return Encoding.ASCII.GetString(value);
    }

    private static string InternHeaderName(ReadOnlySpan<byte> value)
    {
        if (value.Length == 4 && value.SequenceEqual("Host"u8))
        {
            return "Host";
        }

        if (value.Length == 10 && value.SequenceEqual("Connection"u8))
        {
            return "Connection";
        }

        if (value.Length == 6 && value.SequenceEqual("Accept"u8))
        {
            return "Accept";
        }

        if (value.Length == 15 && value.SequenceEqual("Accept-Encoding"u8))
        {
            return "Accept-Encoding";
        }

        if (value.Length == 12 && value.SequenceEqual("Content-Type"u8))
        {
            return "Content-Type";
        }

        if (value.Length == 14 && value.SequenceEqual("Content-Length"u8))
        {
            return "Content-Length";
        }

        if (value.Length == 17 && value.SequenceEqual("Transfer-Encoding"u8))
        {
            return "Transfer-Encoding";
        }

        if (value.Length == 6 && value.SequenceEqual("Expect"u8))
        {
            return "Expect";
        }

        if (value.Length == 10 && value.SequenceEqual("User-Agent"u8))
        {
            return "User-Agent";
        }

        if (value.Length == 6 && value.SequenceEqual("Origin"u8))
        {
            return "Origin";
        }

        if (value.Length == 6 && value.SequenceEqual("Cookie"u8))
        {
            return "Cookie";
        }

        if (value.Length == 7 && value.SequenceEqual("Upgrade"u8))
        {
            return "Upgrade";
        }

        return Encoding.ASCII.GetString(value);
    }

    private static string InternHeaderValue(ReadOnlySpan<byte> value)
    {
        if (value.Length == 10 && value.SequenceEqual("keep-alive"u8))
        {
            return "keep-alive";
        }

        if (value.Length == 5 && value.SequenceEqual("close"u8))
        {
            return "close";
        }

        if (value.Length == 3 && value.SequenceEqual("*/*"u8))
        {
            return "*/*";
        }

        if (value.Length == 8 && value.SequenceEqual("identity"u8))
        {
            return "identity";
        }

        if (value.Length == 16 && value.SequenceEqual("application/json"u8))
        {
            return "application/json";
        }

        return Encoding.ASCII.GetString(value);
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

    private static long ParseContentLengthValue(string raw)
    {
        if (raw.IndexOf(',') >= 0)
        {
            return ParseContentLength(new[] { raw });
        }

        if (!long.TryParse(raw, NumberStyles.None, CultureInfo.InvariantCulture, out var cl) || cl < 0)
        {
            throw new InvalidOperationException("Invalid Content-Length.");
        }

        return cl;
    }

    private static long ParseContentLength(IReadOnlyList<string> values)
    {
        long? parsed = null;
        foreach (var raw in values)
        {
            // A single header value may be comma-separated (proxy join).
            foreach (var part in raw.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
            {
                if (!long.TryParse(part, NumberStyles.None, CultureInfo.InvariantCulture, out var cl) || cl < 0)
                {
                    throw new InvalidOperationException("Invalid Content-Length.");
                }

                if (parsed is null)
                {
                    parsed = cl;
                }
                else if (parsed.Value != cl)
                {
                    throw new InvalidOperationException("Invalid Content-Length.");
                }
            }
        }

        if (parsed is null)
        {
            throw new InvalidOperationException("Invalid Content-Length.");
        }

        return parsed.Value;
    }

    private static bool IsChunkedOnly(string raw)
    {
        var sawChunked = false;
        foreach (var part in raw.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            var semi = part.IndexOf(';');
            var coding = (semi >= 0 ? part[..semi] : part).Trim();
            if (coding.Length == 0)
            {
                continue;
            }

            if (!coding.Equals("chunked", StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException("Unsupported Transfer-Encoding.");
            }

            sawChunked = true;
        }

        if (!sawChunked)
        {
            throw new InvalidOperationException("Unsupported Transfer-Encoding.");
        }

        return true;
    }

    /// <summary>
    /// TE must be exactly <c>chunked</c> (optionally repeated). Any other coding → 400.
    /// </summary>
    private static bool IsChunkedOnly(IReadOnlyList<string> values)
    {
        var sawChunked = false;
        foreach (var raw in values)
        {
            foreach (var part in raw.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
            {
                // Strip transfer-extension parameters (e.g. chunked;foo=bar).
                var semi = part.IndexOf(';');
                var coding = (semi >= 0 ? part[..semi] : part).Trim();
                if (coding.Length == 0)
                {
                    continue;
                }

                if (!coding.Equals("chunked", StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidOperationException("Unsupported Transfer-Encoding.");
                }

                sawChunked = true;
            }
        }

        if (!sawChunked)
        {
            throw new InvalidOperationException("Unsupported Transfer-Encoding.");
        }

        return true;
    }

    private static (bool Continue, string? Unsupported) ClassifyExpectation(
        ParsedHeaderCollection headers)
    {
        if (!headers.TryGetFirst("Expect", out var first))
        {
            return (false, null);
        }

        var values = headers.CountOf("Expect") > 1 ? headers.GetValues("Expect") : new[] { first! };
        var sawContinue = false;
        foreach (var raw in values)
        {
            foreach (var part in raw.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
            {
                if (part.Equals("100-continue", StringComparison.OrdinalIgnoreCase))
                {
                    sawContinue = true;
                }
                else if (part.Length > 0)
                {
                    return (sawContinue, part);
                }
            }
        }

        return (sawContinue, null);
    }

    private static bool IsKeepAlive(string protocol, ParsedHeaderCollection headers)
    {
        if (headers.TryGetFirst("Connection", out var v) && v is not null)
        {
            if (v.Contains("close", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            if (v.Contains("keep-alive", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        // HTTP/1.1 default keep-alive; HTTP/1.0 default close
        return protocol.StartsWith("HTTP/1.1", StringComparison.Ordinal);
    }

    private static (string Path, string QueryString, IReadOnlyDictionary<string, IReadOnlyList<string>> QueryValues, bool IsAbsoluteForm)
        SplitTarget(ReadOnlySpan<byte> target)
    {
        if (target.Length >= 7 &&
            (StartsWithAsciiIgnoreCase(target, "http://"u8) || StartsWithAsciiIgnoreCase(target, "https://"u8)))
        {
            var targetString = Encoding.ASCII.GetString(target);
            if (Uri.TryCreate(targetString, UriKind.Absolute, out var abs))
            {
                targetString = abs.PathAndQuery;
            }

            return SplitTargetString(targetString, isAbsoluteForm: true);
        }

        if (target.Length == 1 && target[0] == (byte)'*')
        {
            return ("/", string.Empty, EmptyQueryValues, false);
        }

        var q = target.IndexOf((byte)'?');
        var pathBytes = q >= 0 ? target[..q] : target;
        var queryBytes = q >= 0 ? target[q..] : ReadOnlySpan<byte>.Empty;
        var path = pathBytes.IsEmpty ? "/" : Encoding.ASCII.GetString(pathBytes);
        if (queryBytes.IsEmpty)
        {
            return (path, string.Empty, EmptyQueryValues, false);
        }

        var queryString = Encoding.ASCII.GetString(queryBytes);
        return (path, queryString, ParseQuery(queryString), false);
    }

    private static (string Path, string QueryString, IReadOnlyDictionary<string, IReadOnlyList<string>> QueryValues, bool IsAbsoluteForm)
        SplitTargetString(string target, bool isAbsoluteForm)
    {
        if (target == "*")
        {
            return ("/", string.Empty, EmptyQueryValues, isAbsoluteForm);
        }

        var q = target.IndexOf('?');
        var path = q < 0 ? (target.Length == 0 ? "/" : target) : (q == 0 ? "/" : target[..q]);
        var queryString = q < 0 ? string.Empty : target[q..];
        var queryValues = ParseQuery(queryString);
        return (path, queryString, queryValues, isAbsoluteForm);
    }

    private static bool StartsWithAsciiIgnoreCase(ReadOnlySpan<byte> value, ReadOnlySpan<byte> prefix)
    {
        if (value.Length < prefix.Length)
        {
            return false;
        }

        for (var i = 0; i < prefix.Length; i++)
        {
            var a = value[i];
            if (a >= (byte)'a' && a <= (byte)'z')
            {
                a = (byte)(a - 32);
            }

            var b = prefix[i];
            if (b >= (byte)'a' && b <= (byte)'z')
            {
                b = (byte)(b - 32);
            }

            if (a != b)
            {
                return false;
            }
        }

        return true;
    }

    internal static IReadOnlyDictionary<string, IReadOnlyList<string>> ParseQuery(string queryString)
    {
        if (string.IsNullOrEmpty(queryString) || queryString == "?")
        {
            return EmptyQueryValues;
        }

        var span = queryString.AsSpan();
        if (span[0] == '?')
        {
            span = span[1..];
        }

        if (span.IsEmpty)
        {
            return EmptyQueryValues;
        }

        var result = new Dictionary<string, IReadOnlyList<string>>(4, StringComparer.OrdinalIgnoreCase);
        while (!span.IsEmpty)
        {
            var amp = span.IndexOf('&');
            var segment = amp >= 0 ? span[..amp] : span;
            span = amp >= 0 ? span[(amp + 1)..] : ReadOnlySpan<char>.Empty;
            if (segment.IsEmpty)
            {
                continue;
            }

            var eq = segment.IndexOf('=');
            var keySpan = eq < 0 ? segment : segment[..eq];
            var valueSpan = eq < 0 ? ReadOnlySpan<char>.Empty : segment[(eq + 1)..];
            var key = DecodeQueryComponent(keySpan);
            var value = DecodeQueryComponent(valueSpan);

            if (result.TryGetValue(key, out var existing))
            {
                var next = new string[existing.Count + 1];
                for (var i = 0; i < existing.Count; i++)
                {
                    next[i] = existing[i];
                }

                next[^1] = value;
                result[key] = next;
            }
            else
            {
                result[key] = new[] { value };
            }
        }

        return result;
    }

    private static string DecodeQueryComponent(ReadOnlySpan<char> value)
    {
        if (value.IsEmpty)
        {
            return string.Empty;
        }

        if (value.IndexOfAny('%', '+') < 0)
        {
            return value.ToString();
        }

        var text = value.ToString();
        if (text.Contains('+', StringComparison.Ordinal))
        {
            text = text.Replace('+', ' ');
        }

        return text.Contains('%', StringComparison.Ordinal) ? Uri.UnescapeDataString(text) : text;
    }

    /// <summary>
    /// Build a streaming Content-Length body. Does not read from the network yet;
    /// leftover header-buffer bytes are captured as a prefix.
    /// </summary>
    private Stream CreateContentLengthBody(long contentLength)
    {
        if (contentLength > _maxBodyBytes)
        {
            throw new InvalidOperationException("Body too large.");
        }

        var prefix = contentLength > int.MaxValue
            ? _input.TakePrefix(int.MaxValue)
            : _input.TakePrefix((int)contentLength);

        return new ElsieRequestBodyStream(_stream, contentLength, _bodyIdleTimeout, prefix);
    }
}
