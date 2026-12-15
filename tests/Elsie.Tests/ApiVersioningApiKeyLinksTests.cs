using System.Text;
using Elsie.Endpoints;
using Elsie.Testing;
using Xunit;

namespace Elsie.Tests;

public class ApiVersioningApiKeyLinksTests
{
    private static string BodyText(ElsieInMemoryResponse response) =>
        Encoding.UTF8.GetString(response.Body);

    private static Dictionary<string, string> Header(string name, string value) =>
        new(StringComparer.OrdinalIgnoreCase) { [name] = value };

    private static ElsieInMemoryHost VersionHost(bool requireVersion = false) =>
        ElsieInMemoryHost.Create(s =>
        {
            s.AddElsieApiVersioning(o => o.RequireVersion = requireVersion);
            s.AddElsieEndpoints(
                b =>
                {
                    b.MapGet("/v1", (ElsieContext ctx) => ElsieResult.Text($"v1:{ctx.ApiVersion()}"))
                        .WithApiVersion("1.0");
                    b.MapGet("/v2", (ElsieContext ctx) => ElsieResult.Text($"v2:{ctx.ApiVersion()}"))
                        .WithApiVersion("2.0");
                    b.MapGet("/both", (ElsieContext ctx) => ElsieResult.Text($"both:{ctx.ApiVersion()}"))
                        .WithApiVersion("1.0", "2.0");
                    b.MapGet("/plain", () => ElsieResult.Text("plain"));
                },
                o => o.ScanEntryAssembly = false);
        });

    [Fact]
    public async Task Api_version_defaults_header_and_query_are_resolved()
    {
        await using var host = VersionHost();

        var v1 = await host.GetAsync("/v1");
        Assert.Equal(200, v1.StatusCode);
        Assert.Equal("v1:1.0", BodyText(v1));
        Assert.Equal("1.0", v1.Headers["api-version"]);

        var v2 = await host.SendAsync("GET", "/v2", headers: Header("X-Api-Version", "2.0"));
        Assert.Equal(200, v2.StatusCode);
        Assert.Equal("v2:2.0", BodyText(v2));

        var query = await host.GetAsync("/both?api-version=2.0");
        Assert.Equal(200, query.StatusCode);
        Assert.Equal("both:2.0", BodyText(query));

        var plain = await host.GetAsync("/plain");
        Assert.Equal(200, plain.StatusCode);
        Assert.Null(plain.Headers["api-version"]);
    }

    [Fact]
    public async Task Unsupported_api_version_returns_400_with_supported_versions()
    {
        await using var host = VersionHost();

        var missing = await host.GetAsync("/v2");
        Assert.Equal(400, missing.StatusCode);
        Assert.Equal("2.0", missing.Headers["api-supported-versions"]);
        Assert.StartsWith("application/problem+json", missing.ContentType, StringComparison.Ordinal);

        var unsupported = await host.SendAsync("GET", "/v1", headers: Header("X-Api-Version", "9.9"));
        Assert.Equal(400, unsupported.StatusCode);
        Assert.Equal("1.0", unsupported.Headers["api-supported-versions"]);
    }

    [Fact]
    public async Task RequireVersion_rejects_missing_version()
    {
        await using var host = VersionHost(requireVersion: true);

        var missing = await host.GetAsync("/v1");
        Assert.Equal(400, missing.StatusCode);
        Assert.Contains("required", BodyText(missing), StringComparison.OrdinalIgnoreCase);
    }

    private static ElsieInMemoryHost ApiKeyHost() =>
        ElsieInMemoryHost.Create(s =>
        {
            s.AddElsieApiKeyAuth(o => o.AddKey("secret", "app", "read", "write"));
            s.AddElsieEndpoints(
                b =>
                {
                    b.MapGet("/secure", (ElsieContext ctx) =>
                            ElsieResult.Text($"{ctx.ApiKeyName()}|{string.Join(",", ctx.ApiKeyScopes())}"))
                        .RequireApiKey();
                    b.MapGet("/open", () => ElsieResult.Text("open")).AllowAnonymous();
                },
                o => o.ScanEntryAssembly = false);
        });

    [Fact]
    public async Task Api_key_auth_accepts_valid_keys_and_rejects_missing_or_wrong_keys()
    {
        await using var host = ApiKeyHost();

        var missing = await host.GetAsync("/secure");
        Assert.Equal(401, missing.StatusCode);
        Assert.StartsWith("ApiKey realm=", missing.Headers["WWW-Authenticate"], StringComparison.Ordinal);

        var wrong = await host.SendAsync("GET", "/secure", headers: Header("X-Api-Key", "nope"));
        Assert.Equal(401, wrong.StatusCode);

        var ok = await host.SendAsync("GET", "/secure", headers: Header("X-Api-Key", "secret"));
        Assert.Equal(200, ok.StatusCode);
        Assert.Equal("app|read,write", BodyText(ok));
    }

    [Fact]
    public async Task Api_key_auth_skips_allow_anonymous_endpoints()
    {
        await using var host = ApiKeyHost();

        var open = await host.GetAsync("/open");
        Assert.Equal(200, open.StatusCode);
        Assert.Equal("open", BodyText(open));
    }

    [Fact]
    public void Links_round_trip_and_format()
    {
        var links = new[]
        {
            new ElsieLink("/page/2", "next", "Next page", "application/json"),
            new ElsieLink("/page/1", "prev")
        };

        var header = ElsieLinks.Format(links);
        Assert.Contains("</page/2>; rel=\"next\"; type=\"application/json\"; title=\"Next page\"", header, StringComparison.Ordinal);

        var parsed = ElsieLinks.Parse(header);
        Assert.Equal(2, parsed.Count);
        Assert.Equal("next", parsed[0].Rel);
        Assert.Equal("/page/2", parsed[0].Uri);
        Assert.Equal("Next page", parsed[0].Title);
        Assert.Equal("prev", parsed[1].Rel);
    }

    [Fact]
    public void Result_WithLink_appends_link_headers()
    {
        var result = ElsieResult.Text("x")
            .WithLink("/a", "next")
            .WithLinks(new ElsieLink("/b", "prev"), new ElsieLink("/c", "first"));

        var values = result.Headers.GetValues("Link");
        Assert.Equal(3, values.Count);
        Assert.Contains("</a>; rel=\"next\"", values[0], StringComparison.Ordinal);
        Assert.Contains("</b>; rel=\"prev\"", values[1], StringComparison.Ordinal);
        Assert.Contains("</c>; rel=\"first\"", values[2], StringComparison.Ordinal);
    }
}
