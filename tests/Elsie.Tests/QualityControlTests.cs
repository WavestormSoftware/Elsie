using System.Globalization;
using System.Text;
using Elsie.Endpoints;
using Elsie.Jobs;
using Elsie.RateLimiting;
using Elsie.Testing;
using Xunit;

namespace Elsie.Tests;

public class QualityControlTests
{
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

    private sealed record Item(int Id, string Name);

    private static ElsieInMemoryHost BindingHost() =>
        ElsieInMemoryHost.Create(s => s.AddElsieEndpoints(
            b =>
            {
                b.MapGet("/items/{id:int}", (int id, string? q = null) => new { id, q });
                b.MapGet("/simple/{id:int}", (int id) => $"id={id}");
                b.MapPost("/items", (Item item) => item);
            },
            o => o.ScanEntryAssembly = false));

    [Fact]
    public async Task Bad_route_binding_inputs_do_not_crash_the_host()
    {
        await using var host = BindingHost();

        var notANumber = await host.GetAsync("/simple/abc");
        Assert.Equal(404, notANumber.StatusCode);

        var overflow = await host.GetAsync("/simple/99999999999999999999999");
        Assert.Equal(404, overflow.StatusCode);

        var missing = await host.GetAsync("/simple");
        Assert.Equal(404, missing.StatusCode);

        var optional = await host.GetAsync("/items/42");
        Assert.Equal(200, optional.StatusCode);
        Assert.Contains("\"id\":42", BodyText(optional), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Wrong_content_type_and_malformed_json_are_4xx_problems()
    {
        await using var host = BindingHost();

        var wrongType = await host.SendAsync(
            "POST",
            "/items",
            body: new MemoryStream(Encoding.UTF8.GetBytes("{\"id\":1,\"name\":\"a\"}")),
            contentLength: 21,
            contentType: "text/plain");
        Assert.Equal(415, wrongType.StatusCode);
        Assert.StartsWith("application/problem+json", wrongType.ContentType, StringComparison.Ordinal);

        var malformed = await host.SendAsync(
            "POST",
            "/items",
            body: new MemoryStream(Encoding.UTF8.GetBytes("{not json")),
            contentLength: 9,
            contentType: "application/json");
        Assert.Equal(400, malformed.StatusCode);
        Assert.StartsWith("application/problem+json", malformed.ContentType, StringComparison.Ordinal);

        var empty = await host.SendAsync(
            "POST",
            "/items",
            body: new MemoryStream([]),
            contentLength: 0,
            contentType: "application/json");
        Assert.Equal(400, empty.StatusCode);
    }

    [Fact]
    public async Task Malformed_accept_headers_never_return_500()
    {
        await using var host = BindingHost();

        foreach (var accept in new[] { ";;;", "garbage", "application/json;q=abc", "text/html;q=2", ",,,", "*/*; q=" })
        {
            var response = await host.SendAsync("GET", "/simple/1", headers: Headers(("Accept", accept)));
            Assert.True(response.StatusCode is 200 or 406, $"Accept '{accept}' gave {response.StatusCode}");
        }
    }

    [Fact]
    public async Task Malformed_range_headers_are_ignored_and_serve_the_full_file()
    {
        var path = Path.Combine(Path.GetTempPath(), "elsie-qc-" + Guid.NewGuid().ToString("N") + ".txt");
        await File.WriteAllTextAsync(path, "0123456789");
        await using var host = ElsieInMemoryHost.Create(s => s.AddElsieEndpoints(
            b => b.MapGet("/file", () => ElsieResults.File(path)),
            o => o.ScanEntryAssembly = false));

        foreach (var range in new[] { "bytes=abc", "bytes=", "bytes=-", "items=0-1", "bytes=1-2-3", "bytes=--2", "bytes=99999999999999999999-" })
        {
            var response = await host.SendAsync("GET", "/file", headers: Headers(("Range", range)));
            Assert.True(response.StatusCode is 200 or 416, $"Range '{range}' gave {response.StatusCode}");
            if (response.StatusCode == 200)
            {
                Assert.Equal("0123456789", BodyText(response));
            }
        }
    }

    private static ElsieInMemoryHost SessionHost() =>
        ElsieInMemoryHost.Create(s =>
        {
            s.AddElsieSession(o => o.CookieName = "sid");
            s.AddElsieEndpoints(
                b => b.MapGet("/get", (ElsieContext ctx) =>
                {
                    var session = ctx.Session();
                    session.Set("user", "ada");
                    return ElsieResult.Text(session.Get<string>("user") ?? "none");
                }),
                o => o.ScanEntryAssembly = false);
        });

    [Fact]
    public async Task Tainted_and_oversized_session_cookies_are_treated_as_new_sessions()
    {
        await using var host = SessionHost();

        foreach (var cookie in new[] { "sid=tampered", "sid=", "sid=" + new string('A', 4096), "sid=../../etc/passwd", "sid=%00%01%02" })
        {
            var response = await host.SendAsync("GET", "/get", headers: Headers(("Cookie", cookie)));
            Assert.Equal(200, response.StatusCode);
            Assert.Equal("ada", BodyText(response));
            Assert.True(response.Headers.Contains("Set-Cookie"));
        }
    }

    private static ElsieInMemoryHost BurstHost() =>
        ElsieInMemoryHost.Create(s =>
        {
            s.AddElsieRateLimiting(o => o.AddPolicy("burst", p =>
                p.FixedWindow(3, TimeSpan.FromMinutes(1), static _ => "same")));
            s.AddElsieEndpoints(
                b =>
                {
                    b.MapGet("/limited", () => "ok").RequireRateLimiting("burst");
                    b.MapGet("/free", () => "ok");
                },
                o => o.ScanEntryAssembly = false);
        });

    [Fact]
    public async Task Rate_limit_burst_allows_the_limit_then_rejects_the_rest()
    {
        await using var host = BurstHost();
        var statuses = new List<int>();
        for (var i = 0; i < 6; i++)
        {
            statuses.Add((await host.GetAsync("/limited")).StatusCode);
        }

        Assert.Equal([200, 200, 200, 429, 429, 429], statuses);
        var blocked = await host.GetAsync("/limited");
        Assert.True(blocked.Headers.TryGetValues("Retry-After", out var retry));
        Assert.NotEmpty(retry!);
        Assert.Equal(200, (await host.GetAsync("/free")).StatusCode);
    }

    private static ElsieInMemoryHost VersionHost() =>
        ElsieInMemoryHost.Create(s =>
        {
            s.AddElsieApiVersioning();
            s.AddElsieEndpoints(
                b =>
                {
                    b.MapGet("/v1", () => "v1").WithApiVersion("1.0");
                    b.MapGet("/v2", () => "v2").WithApiVersion("2.0");
                    b.MapGet("/multi", () => "multi").WithApiVersion("1.0", "2.0");
                },
                o => o.ScanEntryAssembly = false);
        });

    [Fact]
    public async Task Version_resolution_misses_return_400_and_header_wins_over_query()
    {
        await using var host = VersionHost();

        var malformed = await host.SendAsync("GET", "/v1", headers: Headers(("X-Api-Version", "abc")));
        Assert.Equal(400, malformed.StatusCode);
        Assert.Equal("1.0", malformed.Headers["api-supported-versions"]);

        // An empty header value is treated as "no version" and uses the default.
        var emptyHeader = await host.SendAsync("GET", "/v1", headers: Headers(("X-Api-Version", "")));
        Assert.Equal(200, emptyHeader.StatusCode);
        Assert.Equal("1.0", emptyHeader.Headers["api-version"]);

        var wrongQuery = await host.GetAsync("/v1?api-version=9.9");
        Assert.Equal(400, wrongQuery.StatusCode);

        var headerWins = await host.SendAsync(
            "GET",
            "/multi?api-version=2.0",
            headers: Headers(("X-Api-Version", "1.0")));
        Assert.Equal(200, headerWins.StatusCode);
        Assert.Equal("1.0", headerWins.Headers["api-version"]);

        // Missing version resolves to the configured default (1.0), which /multi supports.
        var defaultForMulti = await host.GetAsync("/multi");
        Assert.Equal(200, defaultForMulti.StatusCode);
        Assert.Equal("1.0", defaultForMulti.Headers["api-version"]);
    }

    [Fact]
    public void Cron_edges_handle_leap_days_sunday_and_rollover()
    {
        // 2028 is a leap year: Feb 29 at 09:00 exists.
        var leap = ElsieCron.Parse("0 9 29 2 *");
        var next = leap.NextOccurrence(new DateTimeOffset(2028, 2, 28, 10, 0, 0, TimeSpan.Zero));
        Assert.Equal(new DateTimeOffset(2028, 2, 29, 9, 0, 0, TimeSpan.Zero), next);

        // Day-of-week 7 and 0 both mean Sunday.
        var sundayZero = ElsieCron.Parse("0 0 * * 0");
        var sundaySeven = ElsieCron.Parse("0 0 * * 7");
        var saturday = new DateTimeOffset(2026, 12, 19, 12, 0, 0, TimeSpan.Zero);
        Assert.Equal(DayOfWeek.Sunday, sundayZero.NextOccurrence(saturday)!.Value.DayOfWeek);
        Assert.Equal(sundayZero.NextOccurrence(saturday), sundaySeven.NextOccurrence(saturday));

        // Year rollover from Dec 31 to Jan 1.
        var yearly = ElsieCron.Parse("30 23 31 12 *");
        var newYear = yearly.NextOccurrence(new DateTimeOffset(2026, 12, 31, 23, 45, 0, TimeSpan.Zero));
        Assert.Equal(new DateTimeOffset(2027, 12, 31, 23, 30, 0, TimeSpan.Zero), newYear);

        // Range with step and comma lists.
        var list = ElsieCron.Parse("5,35 */2 * * *");
        var after = list.NextOccurrence(new DateTimeOffset(2026, 1, 1, 0, 10, 0, TimeSpan.Zero));
        Assert.Equal(new DateTimeOffset(2026, 1, 1, 0, 35, 0, TimeSpan.Zero), after);

        // Empty/whitespace arguments are argument errors; malformed expressions are format errors.
        Assert.ThrowsAny<ArgumentException>(() => ElsieCron.Parse(""));
        Assert.ThrowsAny<ArgumentException>(() => ElsieCron.Parse("   "));
        foreach (var bad in new[] { "* * * *", "* * * * * *", "0 * * * 8", "*/0 * * * *", "60 * * * *", "a * * * *", "*/ * * * *", "0 0 32 * *" })
        {
            Assert.Throws<FormatException>(() => ElsieCron.Parse(bad));
        }

        // A syntactically valid but impossible date (Feb 31) has no next occurrence.
        Assert.Null(ElsieCron.Parse("0 0 31 2 *").NextOccurrence(new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero)));
    }
}
