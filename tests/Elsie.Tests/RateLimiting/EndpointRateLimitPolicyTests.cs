using Elsie.Endpoints;
using Elsie.RateLimiting;
using Elsie.Testing;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Elsie.Tests.RateLimiting;

public class EndpointRateLimitPolicyTests
{
    public sealed class LimitModule : ElsieModule
    {
        public LimitModule()
        {
            Get("/free", () => "free");
            Get("/missing-policy", () => "never").RateLimit("nope");
            Get("/default-policy", () => "default").RateLimit();
            var api = Group("/api").RateLimit("api");
            api.Get("/items", () => "items");
        }
    }

    private static ElsieInMemoryHost CreateHost(Action<ElsieRateLimitingOptions> configure) =>
        ElsieInMemoryHost.Create(services =>
        {
            services.AddElsie(o => o.ScanEntryAssembly = false);
            services.AddElsieRateLimiting(configure);
            services.AddElsieModule<LimitModule>();
        });

    private static Action<ElsieRateLimitingOptions> ApiPolicy(int limit = 2) => o =>
        o.AddPolicy("api", p => p.FixedWindow(limit, TimeSpan.FromMinutes(1), static _ => "tester"));

    [Fact]
    public async Task Endpoint_RateLimit_policy_limits_and_emits_standard_headers()
    {
        await using var host = CreateHost(ApiPolicy(limit: 2));

        var first = await host.SendAsync("GET", "/api/items");
        Assert.Equal(200, first.StatusCode);
        Assert.Equal("2", first.Headers.GetValues("RateLimit-Limit").Single());
        Assert.Equal("1", first.Headers.GetValues("RateLimit-Remaining").Single());
        Assert.True(long.TryParse(first.Headers.GetValues("RateLimit-Reset").Single(), out _));

        var second = await host.SendAsync("GET", "/api/items");
        Assert.Equal(200, second.StatusCode);
        Assert.Equal("0", second.Headers.GetValues("RateLimit-Remaining").Single());

        var third = await host.SendAsync("GET", "/api/items");
        Assert.Equal(429, third.StatusCode);
        Assert.True(third.Headers.Contains("Retry-After"));
        Assert.Equal("2", third.Headers.GetValues("RateLimit-Limit").Single());
        Assert.Equal("0", third.Headers.GetValues("RateLimit-Remaining").Single());
    }

    [Fact]
    public async Task Endpoints_without_metadata_are_not_limited_unless_default_policy_exists()
    {
        await using var host = CreateHost(ApiPolicy(limit: 1));

        for (var i = 0; i < 5; i++)
        {
            var response = await host.SendAsync("GET", "/free");
            Assert.Equal(200, response.StatusCode);
            Assert.False(response.Headers.Contains("RateLimit-Limit"));
        }
    }

    [Fact]
    public async Task Default_policy_applies_to_endpoints_without_metadata_and_unnamed_metadata()
    {
        await using var host = CreateHost(o =>
            o.AddDefaultPolicy(p => p.FixedWindow(1, TimeSpan.FromMinutes(1), static _ => "tester")));

        var first = await host.SendAsync("GET", "/free");
        Assert.Equal(200, first.StatusCode);
        var second = await host.SendAsync("GET", "/free");
        Assert.Equal(429, second.StatusCode);

        var unnamed = await host.SendAsync("GET", "/default-policy");
        Assert.Equal(429, unnamed.StatusCode);
    }

    [Fact]
    public async Task Unknown_named_policy_surfaces_as_server_error()
    {
        await using var host = CreateHost(ApiPolicy());

        var response = await host.SendAsync("GET", "/missing-policy");

        Assert.Equal(500, response.StatusCode);
    }
}
