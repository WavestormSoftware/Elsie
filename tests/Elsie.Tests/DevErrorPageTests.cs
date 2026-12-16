using System.Net;
using Elsie.Diagnostics;
using Xunit;

namespace Elsie.Tests;

public class DevErrorPageTests
{
    [Fact]
    public void Sensitive_header_list_redacts_cookie_authorization_and_api_key_style_names()
    {
        var sensitive = new[]
        {
            "Cookie", "Set-Cookie", "Authorization", "Proxy-Authorization",
            "X-Api-Key", "Api-Key", "X-ApiKey", "X-Auth-Token", "X-Access-Token",
            "X-CSRF-Token", "X-Session-Token", "X-Secret", "X-Password"
        };
        foreach (var name in sensitive)
        {
            Assert.True(ElsieDevErrorPageRenderer.IsSensitiveHeader(name), $"{name} must be redacted");
        }

        var visible = new[] { "Accept", "Content-Type", "User-Agent", "X-Custom", "X-Request-Id", "Host" };
        foreach (var name in visible)
        {
            Assert.False(ElsieDevErrorPageRenderer.IsSensitiveHeader(name), $"{name} must not be redacted");
        }

        var ex = new InvalidOperationException("header-redaction-boom");
        var context = new ElsieDevErrorContext
        {
            Exception = ex,
            Method = "GET",
            Path = "/headers",
            Headers = new[]
            {
                new KeyValuePair<string, string>("Accept", "text/html"),
                new KeyValuePair<string, string>("Authorization", "Bearer top-secret-auth"),
                new KeyValuePair<string, string>("Cookie", "session=top-secret-cookie"),
                new KeyValuePair<string, string>("X-Api-Key", "top-secret-api-key"),
                new KeyValuePair<string, string>("Proxy-Authorization", "Basic top-secret-proxy"),
                new KeyValuePair<string, string>("X-Auth-Token", "top-secret-token"),
                new KeyValuePair<string, string>("X-Custom", "visible-custom-value")
            }
        };

        var html = ElsieDevErrorPageRenderer.Render(context);
        Assert.Contains("visible-custom-value", html, StringComparison.Ordinal);
        Assert.Contains("[redacted]", html, StringComparison.Ordinal);
        Assert.DoesNotContain("top-secret", html, StringComparison.Ordinal);
        Assert.DoesNotContain("Bearer", html, StringComparison.Ordinal);
    }

    [Fact]
    public void Source_snippet_lookup_returns_null_for_missing_file_and_caches_reads()
    {
        ElsieDevErrorPageRenderer.ClearSourceCache();
        var missing = Path.Combine(Path.GetTempPath(), $"elsie-missing-{Guid.NewGuid():N}.cs");
        Assert.Null(ElsieDevErrorPageRenderer.GetSourceSnippet(missing, 10));

        var temp = Path.Combine(Path.GetTempPath(), $"elsie-snippet-{Guid.NewGuid():N}.cs");
        try
        {
            File.WriteAllLines(temp, new[]
            {
                "line one",
                "line two",
                "line three",
                "line four",
                "line five"
            });

            var first = ElsieDevErrorPageRenderer.GetSourceSnippet(temp, 3);
            Assert.NotNull(first);
            Assert.Contains(first!, line => line.Number == 3 && line.Text == "line three" && line.IsError);
            Assert.Contains(first!, line => line.Number == 1 && line.Text == "line one" && !line.IsError);

            // Cached read: removing the file afterwards still returns the cached lines.
            File.Delete(temp);
            var cached = ElsieDevErrorPageRenderer.GetSourceSnippet(temp, 3);
            Assert.NotNull(cached);
            Assert.Contains(cached!, line => line.Text == "line three");

            ElsieDevErrorPageRenderer.ClearSourceCache();
            Assert.Null(ElsieDevErrorPageRenderer.GetSourceSnippet(temp, 3));
        }
        finally
        {
            if (File.Exists(temp))
            {
                File.Delete(temp);
            }

            ElsieDevErrorPageRenderer.ClearSourceCache();
        }
    }

    [Fact]
    public void Render_escapes_path_headers_and_exception_message_and_is_self_contained()
    {
        var ex = new InvalidOperationException("<script>alert('exception')</script>");
        var context = new ElsieDevErrorContext
        {
            Exception = ex,
            Method = "GET",
            Path = "/<script>alert('path')</script>",
            QueryString = "?q=<script>alert('query')</script>",
            RequestId = "req-<script>alert('id')</script>",
            RouteMethod = "GET",
            RouteTemplate = "/<script>route</script>",
            HandlerName = "<script>handler</script>",
            EndpointName = "<script>endpoint</script>",
            Routed = true,
            Headers = new[]
            {
                new KeyValuePair<string, string>("X-Custom", "<script>alert('header')</script>")
            }
        };

        var html = ElsieDevErrorPageRenderer.Render(context);

        Assert.DoesNotContain("<script>", html, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("&lt;script&gt;alert(&#39;path&#39;)&lt;/script&gt;", html, StringComparison.Ordinal);
        Assert.Contains("&lt;script&gt;alert(&#39;header&#39;)&lt;/script&gt;", html, StringComparison.Ordinal);
        Assert.Contains("&lt;script&gt;alert(&#39;exception&#39;)&lt;/script&gt;", html, StringComparison.Ordinal);
        Assert.Contains("This page only appears in Development", html, StringComparison.Ordinal);
        Assert.Contains("prefers-color-scheme", html, StringComparison.Ordinal);
        Assert.Contains("font-family: ui-monospace", html, StringComparison.Ordinal);
        Assert.DoesNotContain("<script", html, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("http://", html, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("https://", html, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Render_includes_inner_exception_chain()
    {
        var ex = new InvalidOperationException(
            "outer-message",
            new ArgumentException("inner-message", new FormatException("deepest-message")));
        var context = new ElsieDevErrorContext
        {
            Exception = ex,
            Method = "GET",
            Path = "/inner"
        };

        var html = ElsieDevErrorPageRenderer.Render(context);
        Assert.Contains("outer-message", html, StringComparison.Ordinal);
        Assert.Contains("inner-message", html, StringComparison.Ordinal);
        Assert.Contains("deepest-message", html, StringComparison.Ordinal);
        Assert.Contains("InvalidOperationException", html, StringComparison.Ordinal);
        Assert.Contains("ArgumentException", html, StringComparison.Ordinal);
        Assert.Contains("FormatException", html, StringComparison.Ordinal);
        Assert.Contains("Inner exception", html, StringComparison.Ordinal);
    }
}
