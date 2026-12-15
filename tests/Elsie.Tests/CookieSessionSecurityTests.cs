using System.Text;
using Elsie.Endpoints;
using Elsie.Testing;
using Xunit;

namespace Elsie.Tests;

public class CookieSessionSecurityTests
{
    private static string BodyText(ElsieInMemoryResponse response) =>
        Encoding.UTF8.GetString(response.Body);

    private static string CookieValue(ElsieInMemoryResponse response, string name)
    {
        var setCookie = Assert.Single(response.Headers.GetValues("Set-Cookie"));
        var prefix = name + "=";
        Assert.StartsWith(prefix, setCookie, StringComparison.Ordinal);
        var end = setCookie.IndexOf(';');
        return end < 0 ? setCookie[prefix.Length..] : setCookie[prefix.Length..end];
    }

    private static Dictionary<string, string> Cookie(string name, string value) =>
        new(StringComparer.OrdinalIgnoreCase) { ["Cookie"] = $"{name}={value}" };

    [Fact]
    public void Cookie_prefixes_and_samesite_are_enforced()
    {
        Assert.Throws<ArgumentException>(() =>
            ElsieResult.Text("x").WithCookie("__Host-sid", "v", new ElsieCookieOptions { Secure = false }));

        Assert.Throws<ArgumentException>(() =>
            ElsieResult.Text("x").WithCookie("__Host-sid", "v", new ElsieCookieOptions { Secure = true, Domain = "example.com" }));

        Assert.Throws<ArgumentException>(() =>
            ElsieResult.Text("x").WithCookie("__Secure-sid", "v", new ElsieCookieOptions { Secure = false }));

        Assert.Throws<ArgumentException>(() =>
            ElsieResult.Text("x").WithCookie("sid", "v", new ElsieCookieOptions { SameSite = ElsieSameSite.None, Secure = false }));

        Assert.Throws<ArgumentException>(() =>
            ElsieResult.Text("x").WithCookie("bad name", "v"));

        var host = ElsieResult.Text("x").WithCookie(
            "__Host-sid",
            "v",
            new ElsieCookieOptions { Secure = true, Path = "/" });
        var header = Assert.Single(host.Headers.GetValues("Set-Cookie"));
        Assert.StartsWith("__Host-sid=v; Path=/", header, StringComparison.Ordinal);
        Assert.Contains("; Secure", header, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Quoted_cookie_values_are_unquoted()
    {
        await using var host = ElsieInMemoryHost.Create(s => s.AddElsieEndpoints(
            b => b.MapGet("/cookie", (ElsieContext ctx) => ElsieResult.Text(ctx.Request.GetCookie("a") ?? "none")),
            o => o.ScanEntryAssembly = false));

        var response = await host.SendAsync(
            "GET",
            "/cookie",
            headers: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["Cookie"] = "a=\"hello world\"" });

        Assert.Equal("hello world", BodyText(response));
    }

    private static ElsieInMemoryHost SessionHost() =>
        ElsieInMemoryHost.Create(s =>
        {
            s.AddElsieSession(o => o.CookieName = "sid");
            s.AddElsieEndpoints(
                b =>
                {
                    b.MapGet("/set", (ElsieContext ctx) =>
                    {
                        var session = ctx.Session();
                        session.Set("user", "ada");
                        session.SetFlash("notice", "saved");
                        return ElsieResult.Text("ok");
                    });
                    b.MapGet("/get", (ElsieContext ctx) =>
                    {
                        var session = ctx.Session();
                        return ElsieResult.Text($"{session.Get<string>("user") ?? "none"}|{session.GetFlash<string>("notice") ?? "none"}");
                    });
                    b.MapGet("/abandon", (ElsieContext ctx) =>
                    {
                        ctx.Session().Abandon();
                        return ElsieResult.Text("bye");
                    });
                    b.MapGet("/rotate", (ElsieContext ctx) =>
                    {
                        ctx.Session().RegenerateId();
                        return ElsieResult.Text("rotated");
                    });
                },
                o => o.ScanEntryAssembly = false);
        });

    [Fact]
    public async Task Session_round_trips_values_and_flash_is_read_once()
    {
        await using var host = SessionHost();

        var set = await host.GetAsync("/set");
        var id = CookieValue(set, "sid");
        Assert.False(string.IsNullOrWhiteSpace(id));

        var first = await host.SendAsync("GET", "/get", headers: Cookie("sid", id));
        Assert.Equal("ada|saved", BodyText(first));

        var second = await host.SendAsync("GET", "/get", headers: Cookie("sid", id));
        Assert.Equal("ada|none", BodyText(second));
    }

    [Fact]
    public async Task Session_abandon_deletes_cookie_and_store_entry()
    {
        await using var host = SessionHost();
        var set = await host.GetAsync("/set");
        var id = CookieValue(set, "sid");

        var abandon = await host.SendAsync("GET", "/abandon", headers: Cookie("sid", id));
        var deleteCookie = Assert.Single(abandon.Headers.GetValues("Set-Cookie"));
        Assert.Contains("Max-Age=0", deleteCookie, StringComparison.Ordinal);

        var after = await host.SendAsync("GET", "/get", headers: Cookie("sid", id));
        Assert.Equal("none|none", BodyText(after));
    }

    [Fact]
    public async Task Session_cookie_is_secure_httponly_and_lax_by_default()
    {
        await using var host = SessionHost();
        var set = await host.GetAsync("/set");
        var header = Assert.Single(set.Headers.GetValues("Set-Cookie"));

        Assert.Contains("; Secure", header, StringComparison.Ordinal);
        Assert.Contains("; HttpOnly", header, StringComparison.Ordinal);
        Assert.Contains("; SameSite=Lax", header, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Session_regenerate_id_rotates_the_cookie()
    {
        await using var host = SessionHost();
        var set = await host.GetAsync("/set");
        var id = CookieValue(set, "sid");

        var rotate = await host.SendAsync("GET", "/rotate", headers: Cookie("sid", id));
        var rotated = CookieValue(rotate, "sid");
        Assert.NotEqual(id, rotated);

        var old = await host.SendAsync("GET", "/get", headers: Cookie("sid", id));
        Assert.Equal("none|none", BodyText(old));
    }

    [Fact]
    public async Task Csp_nonce_is_per_request_and_replaces_the_placeholder()
    {
        await using var host = ElsieInMemoryHost.Create(s =>
        {
            s.AddElsieSecurityHeaders(o => o.ContentSecurityPolicy = "script-src 'nonce-{nonce}'; object-src 'none'");
            s.AddElsieEndpoints(
                b => b.MapGet("/page", (ElsieContext ctx) =>
                    ElsieResult.Html($"<script nonce=\"{ElsieCspNonce.Get(ctx)}\">x</script>")),
                o => o.ScanEntryAssembly = false);
        });

        var first = await host.GetAsync("/page");
        var csp = Assert.IsType<string>(first.Headers["Content-Security-Policy"]);
        Assert.DoesNotContain("{nonce}", csp, StringComparison.Ordinal);
        var nonceStart = csp.IndexOf("'nonce-", StringComparison.Ordinal) + "'nonce-".Length;
        var nonce = csp[nonceStart..csp.IndexOf('\'', nonceStart)];
        Assert.Contains(nonce, BodyText(first), StringComparison.Ordinal);
        Assert.Equal("geolocation=(), microphone=(), camera=()", first.Headers["Permissions-Policy"]);

        var second = await host.GetAsync("/page");
        var secondCsp = Assert.IsType<string>(second.Headers["Content-Security-Policy"]);
        Assert.NotEqual(csp, secondCsp);
    }
}
