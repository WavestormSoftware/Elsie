using System.Net;
using Elsie.Auth;
using Elsie.Security;
using Elsie.Web;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Elsie.Auth.Tests;

public class SafeDefaultsTests
{
    private static ElsieApp ProductionApp(Action<IServiceCollection> configure) =>
        ElsieApp.Create()
            .QuietConsole(false)
            .Listen(IPAddress.Loopback, 0)
            .EnvironmentName("Production")
            .Configure(o => o.ScanEntryAssembly = false)
            .Services(configure);

    [Fact]
    public async Task Cookie_auth_without_key_fails_startup_in_production()
    {
        var app = ProductionApp(s => s.AddElsieAuth());

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => app.StartAsync());
        Assert.Contains("TicketKey", ex.Message, StringComparison.Ordinal);
        Assert.Contains("Production", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Cookie_auth_with_explicit_key_starts_in_production()
    {
        var app = ProductionApp(s => s.AddElsieAuth(o =>
        {
            o.Cookie = new ElsieCookieAuthOptions { CookieName = "t" };
            o.Cookie.TicketKeyFromString("test-ticket-key-12345");
        }));

        await using var server = await app.StartAsync();
        Assert.NotEmpty(server.Endpoints);
    }

    [Fact]
    public async Task Cookie_auth_development_key_still_works_in_development()
    {
        var app = ElsieApp.Create()
            .QuietConsole(false)
            .Listen(IPAddress.Loopback, 0)
            .EnvironmentName("Development")
            .Configure(o => o.ScanEntryAssembly = false)
            .Services(s => s.AddElsieAuth());

        await using var server = await app.StartAsync();
        Assert.NotEmpty(server.Endpoints);
    }

    [Fact]
    public async Task Jwt_without_key_or_authority_fails_startup_in_production()
    {
        var app = ProductionApp(s => s.AddElsieAuth(o =>
        {
            o.JwtBearer = new ElsieJwtBearerOptions { Issuer = "https://issuer", Audience = "api" };
        }));

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => app.StartAsync());
        Assert.Contains("JWT", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Antiforgery_without_signing_key_fails_startup_in_production()
    {
        var app = ProductionApp(s => s.AddElsieAntiforgery());

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => app.StartAsync());
        Assert.Contains("antiforgery", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Antiforgery_can_use_cookie_ticket_key_in_production()
    {
        var app = ProductionApp(s =>
        {
            s.AddElsieAuth(o =>
            {
                o.Cookie = new ElsieCookieAuthOptions { CookieName = "t" };
                o.Cookie.TicketKeyFromString("test-ticket-key-12345");
            });
            s.AddElsieAntiforgery();
        });

        await using var server = await app.StartAsync();
        Assert.NotEmpty(server.Endpoints);
    }

    [Fact]
    public async Task Data_protection_without_durable_key_fails_startup_in_production()
    {
        var app = ProductionApp(s => s.AddElsieDataProtection());

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => app.StartAsync());
        Assert.Contains("MasterKey", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Data_protection_with_master_key_starts_in_production()
    {
        var app = ProductionApp(s => s.AddElsieDataProtection(o =>
            o.MasterKey = Enumerable.Range(0, 32).Select(i => (byte)i).ToArray()));

        await using var server = await app.StartAsync();
        Assert.NotEmpty(server.Endpoints);
    }
}
