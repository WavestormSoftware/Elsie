using System.Text;
using Elsie.Binding;
using Xunit;

namespace Elsie.Tests;

public class FormFileTests
{
    [Fact]
    public void Multipart_parses_file_and_field()
    {
        var boundary = "----bound";
        var sb = new StringBuilder();
        sb.Append("--").Append(boundary).Append("\r\n");
        sb.Append("Content-Disposition: form-data; name=\"title\"\r\n\r\n");
        sb.Append("hello\r\n");
        sb.Append("--").Append(boundary).Append("\r\n");
        sb.Append("Content-Disposition: form-data; name=\"file\"; filename=\"a.txt\"\r\n");
        sb.Append("Content-Type: text/plain\r\n\r\n");
        sb.Append("abc\r\n");
        sb.Append("--").Append(boundary).Append("--\r\n");
        var bytes = Encoding.UTF8.GetBytes(sb.ToString());
        using var form = MultipartFormParser.Parse(bytes, $"multipart/form-data; boundary={boundary}", 1024, 5);
        Assert.Equal("hello", form.GetField("title"));
        Assert.Single(form.Files);
        Assert.Equal("a.txt", form.Files[0].FileName);
        Assert.False(form.Files[0].IsFileBacked);
        Assert.Equal("abc", Encoding.UTF8.GetString(form.Files[0].ToArray()));
    }

    [Fact]
    public void Large_file_part_spills_to_temp_file_and_deletes_on_dispose()
    {
        var boundary = "----spill";
        var payload = new string('Z', 5 * 1024 * 1024); // 5 MiB
        var sb = new StringBuilder();
        sb.Append("--").Append(boundary).Append("\r\n");
        sb.Append("Content-Disposition: form-data; name=\"file\"; filename=\"big.bin\"\r\n");
        sb.Append("Content-Type: application/octet-stream\r\n\r\n");
        sb.Append(payload).Append("\r\n");
        sb.Append("--").Append(boundary).Append("--\r\n");
        var bytes = Encoding.UTF8.GetBytes(sb.ToString());

        string? tempPath;
        using (var form = MultipartFormParser.Parse(
                   bytes,
                   $"multipart/form-data; boundary={boundary}",
                   maxFileBytes: 20 * 1024 * 1024,
                   maxFiles: 5,
                   memoryThresholdBytes: 1 * 1024 * 1024))
        {
            Assert.Single(form.Files);
            var file = form.Files[0];
            Assert.True(file.IsFileBacked);
            tempPath = file.TempPath;
            Assert.False(string.IsNullOrEmpty(tempPath));
            Assert.True(File.Exists(tempPath!));
            Assert.Equal(payload.Length, file.Length);
            Assert.Equal(payload, Encoding.UTF8.GetString(file.ToArray()));
        }

        Assert.False(File.Exists(tempPath!));
    }

    [Fact]
    public void MaxFormFiles_still_enforced()
    {
        var boundary = "----many";
        var sb = new StringBuilder();
        for (var i = 0; i < 3; i++)
        {
            sb.Append("--").Append(boundary).Append("\r\n");
            sb.Append($"Content-Disposition: form-data; name=\"f\"; filename=\"{i}.txt\"\r\n\r\n");
            sb.Append("x\r\n");
        }

        sb.Append("--").Append(boundary).Append("--\r\n");
        var bytes = Encoding.UTF8.GetBytes(sb.ToString());
        var ex = Assert.Throws<InvalidOperationException>(() =>
            MultipartFormParser.Parse(bytes, $"multipart/form-data; boundary={boundary}", 1024, maxFiles: 2));
        Assert.Contains("Too many", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    private static byte[] BuildMultipart(
        string boundary,
        params (string Name, string? FileName, string Content)[] parts)
    {
        var sb = new StringBuilder();
        foreach (var part in parts)
        {
            sb.Append("--").Append(boundary).Append("\r\n");
            if (part.FileName is null)
            {
                sb.Append($"Content-Disposition: form-data; name=\"{part.Name}\"\r\n\r\n");
            }
            else
            {
                sb.Append($"Content-Disposition: form-data; name=\"{part.Name}\"; filename=\"{part.FileName}\"\r\n");
                sb.Append("Content-Type: application/octet-stream\r\n\r\n");
            }

            sb.Append(part.Content).Append("\r\n");
        }

        sb.Append("--").Append(boundary).Append("--\r\n");
        return Encoding.UTF8.GetBytes(sb.ToString());
    }

    private static ElsieContext CreateContext(
        byte[] body,
        string? contentType,
        long maxBindBodySize = 4 * 1024 * 1024,
        long maxFormFileBytes = 20 * 1024 * 1024,
        int maxFormFiles = 20,
        long memoryThresholdBytes = 1L * 1024 * 1024)
    {
        var request = new ElsieRequest(
            "POST",
            "/upload",
            body: new MemoryStream(body),
            contentLength: body.Length,
            contentType: contentType);
        return new ElsieContext(
            request,
            new ElsieResponse(),
            new Dictionary<string, string>(),
            maxBindBodySize: maxBindBodySize,
            maxFormFileBytes: maxFormFileBytes,
            maxFormFiles: maxFormFiles,
            multipartMemoryThresholdBytes: memoryThresholdBytes);
    }

    [Fact]
    public void Form_exposes_Get_and_GetFile_aliases()
    {
        var boundary = "----alias";
        var bytes = BuildMultipart(
            boundary,
            ("title", null, "hello"),
            ("file", "a.txt", "abc"));
        using var form = MultipartFormParser.Parse(
            bytes,
            $"multipart/form-data; boundary={boundary}",
            maxFileBytes: 1024,
            maxFiles: 5);
        Assert.Equal("hello", form.Get("title"));
        Assert.Null(form.Get("missing"));
        var file = form.GetFile("file");
        Assert.NotNull(file);
        Assert.Equal("a.txt", file!.FileName);
        Assert.Equal(3, file.Length);
    }

    [Fact]
    public async Task Malformed_multipart_returns_400_problem_details()
    {
        const string boundary = "----bad";
        var missingClose = Encoding.UTF8.GetBytes(
            $"--{boundary}\r\nContent-Disposition: form-data; name=\"title\"\r\n\r\nhello\r\n");
        var ctx = CreateContext(missingClose, $"multipart/form-data; boundary={boundary}");
        var result = await ctx.ReadFormAsync();
        Assert.False(result.IsSuccess);
        Assert.Equal(400, result.Error!.StatusCode);
        Assert.StartsWith("application/problem+json", result.Error.ContentType ?? string.Empty);

        var missingBoundary = await CreateContext(missingClose, "multipart/form-data").ReadFormAsync();
        Assert.False(missingBoundary.IsSuccess);
        Assert.Equal(400, missingBoundary.Error!.StatusCode);
    }

    [Fact]
    public async Task Malformed_part_without_name_returns_400()
    {
        const string boundary = "----noname";
        var body = Encoding.UTF8.GetBytes(
            $"--{boundary}\r\nContent-Disposition: form-data\r\n\r\nvalue\r\n--{boundary}--\r\n");
        var result = await CreateContext(body, $"multipart/form-data; boundary={boundary}").ReadFormAsync();
        Assert.False(result.IsSuccess);
        Assert.Equal(400, result.Error!.StatusCode);
    }

    [Fact]
    public async Task Oversized_body_returns_413_problem_details()
    {
        const string boundary = "----big";
        var bytes = BuildMultipart(boundary, ("title", null, "hello"));
        var ctx = CreateContext(bytes, $"multipart/form-data; boundary={boundary}", maxBindBodySize: 10);
        var result = await ctx.ReadFormAsync();
        Assert.False(result.IsSuccess);
        Assert.Equal(413, result.Error!.StatusCode);
        Assert.StartsWith("application/problem+json", result.Error.ContentType ?? string.Empty);

        var urlEncoded = Encoding.UTF8.GetBytes("title=" + new string('x', 100));
        var form = await CreateContext(urlEncoded, "application/x-www-form-urlencoded", maxBindBodySize: 10)
            .ReadFormAsync();
        Assert.False(form.IsSuccess);
        Assert.Equal(413, form.Error!.StatusCode);
    }

    [Fact]
    public async Task Oversized_file_and_too_many_files_return_413()
    {
        const string boundary = "----limits";
        var bytes = BuildMultipart(boundary, ("file", "big.bin", new string('x', 200)));
        var tooBig = await CreateContext(
            bytes,
            $"multipart/form-data; boundary={boundary}",
            maxFormFileBytes: 50).ReadFormAsync();
        Assert.False(tooBig.IsSuccess);
        Assert.Equal(413, tooBig.Error!.StatusCode);
        Assert.Contains("exceeds max size", tooBig.Error.Body.HasValue
            ? Encoding.UTF8.GetString(tooBig.Error.Body.Value.Span)
            : string.Empty, StringComparison.OrdinalIgnoreCase);

        var two = BuildMultipart(
            boundary,
            ("f", "a.txt", "one"),
            ("f", "b.txt", "two"));
        var tooMany = await CreateContext(
            two,
            $"multipart/form-data; boundary={boundary}",
            maxFormFiles: 1).ReadFormAsync();
        Assert.False(tooMany.IsSuccess);
        Assert.Equal(413, tooMany.Error!.StatusCode);
    }

    [Fact]
    public async Task Unsupported_form_content_type_returns_415()
    {
        var result = await CreateContext("{}"u8.ToArray(), "application/json").ReadFormAsync();
        Assert.False(result.IsSuccess);
        Assert.Equal(415, result.Error!.StatusCode);
    }

    [Fact]
    public async Task ReadFormAsync_returns_fields_and_files_with_disposal()
    {
        const string boundary = "----ok";
        var bytes = BuildMultipart(
            boundary,
            ("title", null, "hello"),
            ("file", "a.txt", "file-content"));
        var ctx = CreateContext(
            bytes,
            $"multipart/form-data; boundary={boundary}",
            memoryThresholdBytes: 4);
        var result = await ctx.ReadFormAsync();
        Assert.True(result.IsSuccess);
        await using var form = result.Value!;
        Assert.Equal("hello", form.Get("title"));
        var file = form.GetFile("file");
        Assert.NotNull(file);
        Assert.True(file!.IsFileBacked);
        Assert.Equal("a.txt", file.FileName);
        Assert.Equal("application/octet-stream", file.ContentType);
        Assert.Equal(12, file.Length);
        await using var stream = file.OpenReadStream();
        using var reader = new StreamReader(stream);
        Assert.Equal("file-content", await reader.ReadToEndAsync());
    }

    [Fact]
    public void Failed_parse_cleans_up_earlier_spilled_temp_files()
    {
        const string boundary = "----leak";
        // First file spills (64 bytes > 16-byte threshold); second exceeds maxFileBytes (32)
        // and aborts the parse — the temp file from the first part must be removed.
        var bytes = BuildMultipart(
            boundary,
            ("a", "first.bin", new string('a', 64)),
            ("b", "second.bin", new string('b', 100)));
        var before = Directory.GetFiles(Path.GetTempPath(), "elsie-upload-*.part").ToHashSet();
        var ex = Assert.Throws<InvalidOperationException>(() =>
            MultipartFormParser.Parse(
                bytes,
                $"multipart/form-data; boundary={boundary}",
                maxFileBytes: 32,
                maxFiles: 5,
                memoryThresholdBytes: 16));
        Assert.Contains("exceeds max size", ex.Message, StringComparison.OrdinalIgnoreCase);
        var after = Directory.GetFiles(Path.GetTempPath(), "elsie-upload-*.part").ToHashSet();
        Assert.Empty(after.Except(before));
    }

    [Fact]
    public async Task ParseAsync_stream_path_works()
    {
        var boundary = "----stream";
        var sb = new StringBuilder();
        sb.Append("--").Append(boundary).Append("\r\n");
        sb.Append("Content-Disposition: form-data; name=\"file\"; filename=\"s.txt\"\r\n\r\n");
        sb.Append("streamed\r\n");
        sb.Append("--").Append(boundary).Append("--\r\n");
        await using var ms = new MemoryStream(Encoding.UTF8.GetBytes(sb.ToString()));
        await using var form = await MultipartFormParser.ParseAsync(
            ms,
            $"multipart/form-data; boundary={boundary}",
            maxFileBytes: 1024,
            maxFiles: 5);
        Assert.Equal("streamed", Encoding.UTF8.GetString(form.Files[0].ToArray()));
    }
}
