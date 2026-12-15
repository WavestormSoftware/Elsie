using Elsie.Cors;
using Elsie.Endpoints;
using Elsie.Testing;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Elsie.Cors.Tests;

public class CorsEndpointPolicyTests
{
    public sealed class PolicyModule : ElsieModule
    {
        public PolicyModule()
        {
            Get("/default", () => "default");
            Get("/web", () => "web").RequireCors("web");
            Get("/boom", (ElsieContext _) => throw new InvalidOperationException("boom")).RequireCors("web");
        }
    }

    private static ElsieInMemoryHost CreateHost() =>
        ElsieInMemoryHost.Create(services =>
        {
            services.AddElsie(o => o.ScanEntryAssembly = false);
            services.AddElsieCors(o =>
            {
                o.AddDefaultPolicy(p => p.AllowOrigin("https://app.example").AllowMethod("GET"));
                o.AddPolicy("web", p => p
                    .AllowOrigin("https://web.example")
                    .AllowMethods("GET", "POST")
                    .AllowHeaders("Content-Type")
                    .WithExposedHeaders("X-Trace")
                    .SetPreflightMaxAge(TimeSpan.FromMinutes(5)));
            });
            services.AddElsieModule<PolicyModule>();
        });

    private static Dictionary<string, string> Headers(params (string Name, string Value)[] values) =>
        values.ToDictionary(static v => v.Name, static v => v.Value, StringComparer.OrdinalIgnoreCase);

    private static string Vary(ElsieInMemoryResponse response) =>
        string.Join(",", response.Headers.GetValues("Vary"));

    [Fact]
    public async Task Endpoint_RequireCors_selects_named_policy_on_actual_response()
    {
        await using var host = CreateHost();

        var allowed = await host.SendAsync(
            "GET",
            "/web",
            headers: Headers(("Origin", "https://web.example")));

        Assert.Equal(200, allowed.StatusCode);
        Assert.Equal("https://web.example", allowed.Headers.GetValues("Access-Control-Allow-Origin").Single());
        Assert.Contains("Origin", Vary(allowed), StringComparison.OrdinalIgnoreCase);

        var otherOrigin = await host.SendAsync(
            "GET",
            "/web",
            headers: Headers(("Origin", "https://app.example")));

        Assert.Equal(200, otherOrigin.StatusCode);
        Assert.False(otherOrigin.Headers.Contains("Access-Control-Allow-Origin"));
        Assert.Contains("Origin", Vary(otherOrigin), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Preflight_uses_endpoint_cors_metadata_and_varies()
    {
        await using var host = CreateHost();

        var response = await host.SendAsync(
            "OPTIONS",
            "/web",
            headers: Headers(
                ("Origin", "https://web.example"),
                ("Access-Control-Request-Method", "GET"),
                ("Access-Control-Request-Headers", "Content-Type")));

        Assert.Equal(204, response.StatusCode);
        Assert.Equal("https://web.example", response.Headers.GetValues("Access-Control-Allow-Origin").Single());
        Assert.Contains(
            "GET",
            response.Headers.GetValues("Access-Control-Allow-Methods").Single(),
            StringComparison.OrdinalIgnoreCase);
        Assert.Equal("300", response.Headers.GetValues("Access-Control-Max-Age").Single());

        var vary = Vary(response);
        Assert.Contains("Origin", vary, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Access-Control-Request-Method", vary, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Access-Control-Request-Headers", vary, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Preflight_denied_origin_has_no_acao_but_still_varies()
    {
        await using var host = CreateHost();

        var response = await host.SendAsync(
            "OPTIONS",
            "/web",
            headers: Headers(
                ("Origin", "https://evil.example"),
                ("Access-Control-Request-Method", "GET")));

        Assert.Equal(204, response.StatusCode);
        Assert.False(response.Headers.Contains("Access-Control-Allow-Origin"));
        Assert.Contains("Origin", Vary(response), StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Access-Control-Request-Method", Vary(response), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Cors_headers_are_applied_to_404_and_405()
    {
        await using var host = CreateHost();

        var notFound = await host.SendAsync(
            "GET",
            "/missing",
            headers: Headers(("Origin", "https://app.example")));

        Assert.Equal(404, notFound.StatusCode);
        Assert.Equal("https://app.example", notFound.Headers.GetValues("Access-Control-Allow-Origin").Single());
        Assert.Contains("Origin", Vary(notFound), StringComparison.OrdinalIgnoreCase);

        var notAllowed = await host.SendAsync(
            "POST",
            "/default",
            headers: Headers(("Origin", "https://app.example")));

        Assert.Equal(405, notAllowed.StatusCode);
        Assert.Contains("GET", notAllowed.Headers.GetValues("Allow").Single(), StringComparison.OrdinalIgnoreCase);
        Assert.Equal("https://app.example", notAllowed.Headers.GetValues("Access-Control-Allow-Origin").Single());
    }

    [Fact]
    public async Task Cors_headers_are_applied_to_500_responses()
    {
        await using var host = CreateHost();

        var response = await host.SendAsync(
            "GET",
            "/boom",
            headers: Headers(("Origin", "https://web.example")));

        Assert.Equal(500, response.StatusCode);
        Assert.Equal("https://web.example", response.Headers.GetValues("Access-Control-Allow-Origin").Single());
    }
}
