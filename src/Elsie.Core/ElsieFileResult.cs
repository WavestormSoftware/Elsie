using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Elsie;

/// <summary>
/// Disk-backed file results for <see cref="ElsieResults.File(string, string?, string?)"/>:
/// strong ETag, Last-Modified, conditional GET (304), single byte ranges (206 / 416) and If-Range.
/// </summary>
internal static class ElsieFileResult
{
    private enum RangeKind
    {
        Ignore = 0,
        Satisfiable = 1,
        Unsatisfiable = 2
    }

    public static ElsieResult Create(string path, string? contentType, string? downloadName, ElsieRequest request)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(request);

        var full = Path.GetFullPath(path);
        if (!File.Exists(full))
        {
            return ElsieResult.NotFound("File not found.");
        }

        var info = new FileInfo(full);
        var etag = ComputeEtag(info);
        var lastModified = info.LastWriteTimeUtc;
        var lastModifiedText = lastModified.ToString("R", CultureInfo.InvariantCulture);
        contentType ??= GuessContentType(full);

        // RFC 9110 §13.2.2: If-None-Match takes precedence over If-Modified-Since.
        if (request.GetHeader("If-None-Match") is { } ifNoneMatch)
        {
            if (IfNoneMatchMatches(ifNoneMatch, etag))
            {
                return ElsieResult.NotModified()
                    .WithHeader("ETag", etag)
                    .WithHeader("Last-Modified", lastModifiedText)
                    .WithHeader("Accept-Ranges", "bytes");
            }
        }
        else if (request.GetHeader("If-Modified-Since") is { } ifModifiedSince && IfModifiedSinceMatches(ifModifiedSince, lastModified))
        {
            return ElsieResult.NotModified()
                .WithHeader("ETag", etag)
                .WithHeader("Last-Modified", lastModifiedText)
                .WithHeader("Accept-Ranges", "bytes");
        }

        var length = info.Length;
        long start = 0;
        var count = length;
        var status = 200;

        if (request.GetHeader("Range") is { Length: > 0 } rangeHeader &&
            IfRangeAllows(request.GetHeader("If-Range"), etag, lastModified))
        {
            var kind = ParseRange(rangeHeader, length, out var rangeStart, out var rangeCount);
            if (kind == RangeKind.Unsatisfiable)
            {
                return ElsieResult.Problem(
                        416,
                        "Range Not Satisfiable",
                        $"Requested range is not satisfiable for a {length}-byte file.")
                    .WithHeader("Content-Range", $"bytes */{length}")
                    .WithHeader("ETag", etag)
                    .WithHeader("Last-Modified", lastModifiedText)
                    .WithHeader("Accept-Ranges", "bytes");
            }

            if (kind == RangeKind.Satisfiable)
            {
                start = rangeStart;
                count = rangeCount;
                status = 206;
            }
        }

        ElsieResult result;
        if (request.Method.Equals("HEAD", StringComparison.OrdinalIgnoreCase))
        {
            result = ElsieResult.Bytes(ReadOnlyMemory<byte>.Empty, contentType, status);
        }
        else
        {
            var filePath = full;
            var sliceStart = start;
            var sliceLength = count;
            result = ElsieResult.Stream(
                async (output, ct) =>
                {
                    await using var fs = new FileStream(
                        filePath,
                        FileMode.Open,
                        FileAccess.Read,
                        FileShare.Read,
                        bufferSize: 64 * 1024,
                        options: FileOptions.Asynchronous | FileOptions.SequentialScan);
                    if (sliceStart > 0)
                    {
                        fs.Seek(sliceStart, SeekOrigin.Begin);
                    }

                    var buffer = new byte[64 * 1024];
                    var remaining = sliceLength;
                    while (remaining > 0)
                    {
                        var toRead = (int)Math.Min(buffer.Length, remaining);
                        var read = await fs.ReadAsync(buffer.AsMemory(0, toRead), ct).ConfigureAwait(false);
                        if (read == 0)
                        {
                            break;
                        }

                        await output.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
                        remaining -= read;
                    }
                },
                contentType,
                status);
        }

        result = result
            .WithHeader("Content-Length", count.ToString(CultureInfo.InvariantCulture))
            .WithHeader("Accept-Ranges", "bytes")
            .WithHeader("ETag", etag)
            .WithHeader("Last-Modified", lastModifiedText);

        if (status == 206)
        {
            result = result.WithHeader("Content-Range", $"bytes {start}-{start + count - 1}/{length}");
        }

        if (downloadName is not null)
        {
            result = result.WithHeader("Content-Disposition", ContentDisposition(downloadName));
        }

        return result;
    }

    private static string ComputeEtag(FileInfo info)
    {
        var raw = $"{info.Length:x}-{info.LastWriteTimeUtc.Ticks:x}";
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(raw));
        return "\"" + Convert.ToHexString(hash.AsSpan(0, 8)).ToLowerInvariant() + "\"";
    }

    private static bool IfNoneMatchMatches(string ifNoneMatch, string etag)
    {
        foreach (var part in ifNoneMatch.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            if (part == "*")
            {
                return true;
            }

            var candidate = part.StartsWith("W/", StringComparison.Ordinal) ? part[2..].Trim() : part;
            if (string.Equals(candidate, etag, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IfModifiedSinceMatches(string ifModifiedSince, DateTime lastModified) =>
        DateTimeOffset.TryParse(
            ifModifiedSince,
            CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal,
            out var since) &&
        lastModified <= since.UtcDateTime.AddSeconds(1);

    private static bool IfRangeAllows(string? ifRange, string etag, DateTime lastModified)
    {
        if (string.IsNullOrWhiteSpace(ifRange))
        {
            return true;
        }

        ifRange = ifRange.Trim();
        if (ifRange.StartsWith('"') || ifRange.StartsWith("W/", StringComparison.OrdinalIgnoreCase))
        {
            // RFC 9110 §13.1.5: If-Range uses strong comparison; weak validators never match.
            return ifRange.StartsWith('"') && string.Equals(ifRange, etag, StringComparison.Ordinal);
        }

        return DateTimeOffset.TryParse(
                   ifRange,
                   CultureInfo.InvariantCulture,
                   DateTimeStyles.AssumeUniversal,
                   out var date) &&
               lastModified <= date.UtcDateTime.AddSeconds(1);
    }

    private static RangeKind ParseRange(string header, long length, out long start, out long count)
    {
        start = 0;
        count = 0;
        if (!header.StartsWith("bytes=", StringComparison.OrdinalIgnoreCase))
        {
            return RangeKind.Ignore;
        }

        var spec = header["bytes=".Length..].Trim();
        // Multi-range requests are served as a normal 200 (allowed by RFC 9110 §14.2).
        if (spec.Length == 0 || spec.Contains(',', StringComparison.Ordinal))
        {
            return RangeKind.Ignore;
        }

        var dash = spec.IndexOf('-');
        if (dash < 0)
        {
            return RangeKind.Ignore;
        }

        var fromText = spec[..dash].Trim();
        var toText = spec[(dash + 1)..].Trim();

        if (fromText.Length == 0)
        {
            // Suffix range: last N bytes.
            if (!long.TryParse(toText, NumberStyles.None, CultureInfo.InvariantCulture, out var suffix))
            {
                return RangeKind.Ignore;
            }

            if (suffix <= 0 || length == 0)
            {
                return RangeKind.Unsatisfiable;
            }

            start = Math.Max(0, length - suffix);
            count = length - start;
            return RangeKind.Satisfiable;
        }

        if (!long.TryParse(fromText, NumberStyles.None, CultureInfo.InvariantCulture, out var from))
        {
            return RangeKind.Ignore;
        }

        if (from >= length)
        {
            return RangeKind.Unsatisfiable;
        }

        long end = length - 1;
        if (toText.Length > 0)
        {
            if (!long.TryParse(toText, NumberStyles.None, CultureInfo.InvariantCulture, out end) || end < from)
            {
                return RangeKind.Ignore;
            }

            end = Math.Min(end, length - 1);
        }

        start = from;
        count = end - from + 1;
        return count > 0 ? RangeKind.Satisfiable : RangeKind.Unsatisfiable;
    }

    private static string ContentDisposition(string downloadName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(downloadName);
        foreach (var c in downloadName)
        {
            if (c is '\r' or '\n' or '\0')
            {
                throw new ArgumentException("Download name contains invalid control characters.", nameof(downloadName));
            }
        }

        var escaped = downloadName.Replace("\"", "'", StringComparison.Ordinal);
        return $"attachment; filename=\"{escaped}\"; filename*=UTF-8''{Uri.EscapeDataString(downloadName)}";
    }

    private static string GuessContentType(string path) =>
        Path.GetExtension(path).ToLowerInvariant() switch
        {
            ".html" or ".htm" => "text/html; charset=utf-8",
            ".css" => "text/css; charset=utf-8",
            ".js" or ".mjs" => "text/javascript; charset=utf-8",
            ".json" => "application/json; charset=utf-8",
            ".txt" or ".md" => "text/plain; charset=utf-8",
            ".csv" => "text/csv; charset=utf-8",
            ".xml" => "application/xml; charset=utf-8",
            ".svg" => "image/svg+xml",
            ".png" => "image/png",
            ".jpg" or ".jpeg" => "image/jpeg",
            ".gif" => "image/gif",
            ".webp" => "image/webp",
            ".ico" => "image/x-icon",
            ".pdf" => "application/pdf",
            ".zip" => "application/zip",
            ".gz" => "application/gzip",
            ".mp3" => "audio/mpeg",
            ".mp4" => "video/mp4",
            ".woff" => "font/woff",
            ".woff2" => "font/woff2",
            _ => "application/octet-stream"
        };
}
