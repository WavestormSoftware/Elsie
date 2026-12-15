using System.Text;
using Elsie.Endpoints;
using Elsie.Middleware;
using Elsie.Testing;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Elsie.Tests;

public class FileResultsAndCachingTests
{
    private static string WriteTempFile(string content, string name = "data.txt")
    {
        var dir = Path.Combine(Path.GetTempPath(), "elsie-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, name);
        File.WriteAllText(path, content);
        return path;
    }

    private static string BodyText(ElsieInMemoryResponse response) =>
        Encoding.UTF8.GetString(response.Body);

    private static Dictionary<string, string> Headers(params (string Name, string Value)[] pairs)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, value) in pairs)
        {
            map[name] = value;
        }

        return map;
    }

    private static ElsieInMemoryHost FileHost(string path) =>
        ElsieInMemoryHost.Create(s => s.AddElsieEndpoints(
            b => b.MapGet("/file", () => ElsieResults.File(path)),
            o => o.ScanEntryAssembly = false));

    [Fact]
    public async Task File_result_serves_etag_last_modified_and_accept_ranges()
    {
        var path = WriteTempFile("0123456789");
        await using var host = FileHost(path);

        var response = await host.GetAsync("/file");

        Assert.Equal(200, response.StatusCode);
        Assert.Equal("0123456789", BodyText(response));
        Assert.StartsWith("text/plain", response.ContentType, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("bytes", response.Headers["Accept-Ranges"]);
        Assert.Equal("10", response.Headers["Content-Length"]);
        Assert.StartsWith("\"", response.Headers["ETag"], StringComparison.Ordinal);
        Assert.True(
            DateTimeOffset.TryParse(response.Headers["Last-Modified"], System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AssumeUniversal, out _));
    }

    [Fact]
    public async Task File_result_range_returns_206_and_unsatisfiable_416()
    {
        var path = WriteTempFile("0123456789");
        await using var host = FileHost(path);

        var bounded = await host.SendAsync("GET", "/file", headers: Headers(("Range", "bytes=2-5")));
        Assert.Equal(206, bounded.StatusCode);
        Assert.Equal("2345", BodyText(bounded));
        Assert.Equal("bytes 2-5/10", bounded.Headers["Content-Range"]);
        Assert.Equal("4", bounded.Headers["Content-Length"]);

        var suffix = await host.SendAsync("GET", "/file", headers: Headers(("Range", "bytes=-3")));
        Assert.Equal(206, suffix.StatusCode);
        Assert.Equal("789", BodyText(suffix));
        Assert.Equal("bytes 7-9/10", suffix.Headers["Content-Range"]);

        var unsatisfiable = await host.SendAsync("GET", "/file", headers: Headers(("Range", "bytes=20-")));
        Assert.Equal(416, unsatisfiable.StatusCode);
        Assert.Equal("bytes */10", unsatisfiable.Headers["Content-Range"]);
        Assert.StartsWith("application/problem+json", unsatisfiable.ContentType, StringComparison.Ordinal);
    }

    [Fact]
    public async Task File_result_conditional_and_if_range_validation()
    {
        var path = WriteTempFile("0123456789");
        await using var host = FileHost(path);
        var first = await host.GetAsync("/file");
        var etag = Assert.IsType<string>(first.Headers["ETag"]);

        var notModified = await host.SendAsync("GET", "/file", headers: Headers(("If-None-Match", etag)));
        Assert.Equal(304, notModified.StatusCode);
        Assert.Empty(notModified.Body);
        Assert.Equal(etag, notModified.Headers["ETag"]);

        var ifModifiedSince = await host.SendAsync(
            "GET",
            "/file",
            headers: Headers(("If-Modified-Since", DateTimeOffset.UtcNow.AddDays(1).ToString("R"))));
        Assert.Equal(304, ifModifiedSince.StatusCode);

        var ifRangeMatch = await host.SendAsync(
            "GET",
            "/file",
            headers: Headers(("Range", "bytes=0-1"), ("If-Range", etag)));
        Assert.Equal(206, ifRangeMatch.StatusCode);
        Assert.Equal("01", BodyText(ifRangeMatch));

        var ifRangeStale = await host.SendAsync(
            "GET",
            "/file",
            headers: Headers(("Range", "bytes=0-1"), ("If-Range", "\"stale\"")));
        Assert.Equal(200, ifRangeStale.StatusCode);
        Assert.Equal("0123456789", BodyText(ifRangeStale));

        var invalidRange = await host.SendAsync("GET", "/file", headers: Headers(("Range", "bytes=5-2")));
        Assert.Equal(200, invalidRange.StatusCode);
        Assert.Equal("0123456789", BodyText(invalidRange));
    }

    [Fact]
    public async Task File_result_missing_path_is_404_problem()
    {
        var path = Path.Combine(Path.GetTempPath(), "elsie-missing-" + Guid.NewGuid().ToString("N") + ".txt");
        await using var host = FileHost(path);

        var response = await host.GetAsync("/file");

        Assert.Equal(404, response.StatusCode);
        Assert.StartsWith("application/problem+json", response.ContentType, StringComparison.Ordinal);
    }

    [Fact]
    public async Task WithVary_appends_and_dedupes_tokens()
    {
        await using var host = ElsieInMemoryHost.Create(s => s.AddElsieEndpoints(
            b => b.MapGet("/vary", () => ElsieResult.Text("ok").WithHeader("Vary", "Accept-Encoding").WithVary("Origin", "accept-encoding")),
            o => o.ScanEntryAssembly = false));

        var response = await host.GetAsync("/vary");

        Assert.Equal("Accept-Encoding, Origin", response.Headers["Vary"]);
    }

    [Fact]
    public async Task Output_cache_varies_by_query_and_header_and_invalidates_by_tag()
    {
        var hits = 0;
        var store = new InMemoryOutputCacheStore(new ElsieOutputCachingOptions());
        await using var host = ElsieInMemoryHost.Create(s =>
        {
            s.AddSingleton<IOutputCacheStore>(store);
            s.AddOutputCaching();
            s.AddElsieEndpoints(
                b => b.MapGet("/cached", (ElsieContext ctx) =>
                        ElsieResult.Text($"hit-{Interlocked.Increment(ref hits)}"))
                    .WithOutputCache(p => p.VaryByQuery("lang").VaryByHeader("X-Variant"))
                    .WithOutputCacheTag("items"),
                o => o.ScanEntryAssembly = false);
        });

        var first = await host.SendAsync("GET", "/cached?lang=en", headers: Headers(("X-Variant", "a")));
        var again = await host.SendAsync("GET", "/cached?lang=en", headers: Headers(("X-Variant", "a")));
        Assert.Equal(BodyText(first), BodyText(again));
        Assert.Equal(1, hits);

        var otherLang = await host.SendAsync("GET", "/cached?lang=fr", headers: Headers(("X-Variant", "a")));
        Assert.NotEqual(BodyText(first), BodyText(otherLang));
        Assert.Equal(2, hits);

        var otherHeader = await host.SendAsync("GET", "/cached?lang=en", headers: Headers(("X-Variant", "b")));
        Assert.NotEqual(BodyText(first), BodyText(otherHeader));
        Assert.Equal(3, hits);

        Assert.True(store.Count >= 3);
        await store.RemoveByTagAsync("items");
        Assert.Equal(0, store.Count);

        var afterInvalidation = await host.SendAsync("GET", "/cached?lang=en", headers: Headers(("X-Variant", "a")));
        Assert.NotEqual(BodyText(first), BodyText(afterInvalidation));
        Assert.Equal(4, hits);
    }
}
