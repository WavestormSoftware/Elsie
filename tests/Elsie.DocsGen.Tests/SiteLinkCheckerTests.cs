using Elsie.DocsGen;
using Xunit;

namespace Elsie.DocsGen.Tests;

public sealed class SiteLinkCheckerTests
{
    private static string CreateSite()
    {
        var root = Path.Combine(Path.GetTempPath(), "elsie-site-check-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(root, "guide"));
        Directory.CreateDirectory(Path.Combine(root, "empty-dir"));
        File.WriteAllText(Path.Combine(root, "guide", "index.html"), "<html><body><a href=\"../index.html\">Home</a></body></html>");
        File.WriteAllText(
            Path.Combine(root, "index.html"),
            """
            <html><body>
            <a href="guide/index.html">Good</a>
            <a href="guide/">Good directory index</a>
            <a href="https://example.com/missing.html">External</a>
            <a href="#main">Fragment</a>
            <a href="?q=1">Query</a>
            <a href="missing.html">Missing file</a>
            <a href="../outside.html">Outside site</a>
            <a href="empty-dir/">Directory without index</a>
            </body></html>
            """);
        return root;
    }

    [Fact]
    public void Finds_Missing_Files_Outside_Links_And_Directories_Without_Index()
    {
        var root = CreateSite();
        try
        {
            var broken = SiteLinkChecker.FindBrokenLinks(root);

            Assert.Equal(3, broken.Count);
            Assert.Contains(broken, entry => entry.Contains("index.html: missing.html (missing missing.html)", StringComparison.Ordinal));
            Assert.Contains(broken, entry => entry.Contains("index.html: ../outside.html (outside site)", StringComparison.Ordinal));
            Assert.Contains(broken, entry => entry.Contains("index.html: empty-dir/ (directory has no index.html)", StringComparison.Ordinal));
            Assert.DoesNotContain(broken, entry => entry.Contains("example.com", StringComparison.Ordinal));
            Assert.DoesNotContain(broken, entry => entry.Contains("#main", StringComparison.Ordinal));
            Assert.DoesNotContain(broken, entry => entry.Contains("guide/index.html", StringComparison.Ordinal));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void Resolves_Relative_Links_From_Nested_Pages_And_Decodes_Html_Entities()
    {
        var root = CreateSite();
        try
        {
            File.WriteAllText(
                Path.Combine(root, "guide", "index.html"),
                "<a href=\"../index.html?x=1&amp;y=2\">Home</a><a href=\"missing-in-guide.html\">Bad</a>");
            var broken = SiteLinkChecker.FindBrokenLinks(root);

            Assert.Contains("guide/index.html: missing-in-guide.html (missing guide/missing-in-guide.html)", broken);
            Assert.DoesNotContain(broken, entry => entry.Contains("../index.html", StringComparison.Ordinal));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void Missing_Site_Directory_Is_Reported()
    {
        var missing = Path.Combine(Path.GetTempPath(), "elsie-missing-site-" + Guid.NewGuid().ToString("N"));

        var broken = SiteLinkChecker.FindBrokenLinks(missing);

        Assert.Single(broken);
        Assert.Contains("Site directory does not exist", broken[0]);
    }
}
