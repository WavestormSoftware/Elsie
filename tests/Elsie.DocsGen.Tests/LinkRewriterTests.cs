using Elsie.DocsGen;
using Xunit;

namespace Elsie.DocsGen.Tests;

public sealed class LinkRewriterTests
{
    private static readonly Dictionary<string, string> PageMap = new(StringComparer.Ordinal)
    {
        ["README.md"] = "index.html",
        ["docs/getting-started.md"] = "docs/getting-started.html",
        ["docs/auth.md"] = "docs/auth.html",
        ["docs/guide/index.md"] = "guide/index.html",
        ["docs/guide/getting-started.md"] = "guide/getting-started.html",
        ["docs/guide/security.md"] = "guide/security.html",
        ["api/index.html"] = "api/index.html",
    };

    [Fact]
    public void Relative_Doc_Link_Rewrites_To_Site_Html_With_Fragment_And_Query()
    {
        var result = LinkRewriter.Rewrite(
            "../auth.md?x=1#gates",
            "docs/guide/security.md",
            "guide/security.html",
            PageMap);

        Assert.Equal("../docs/auth.html?x=1#gates", result);
    }

    [Fact]
    public void Sibling_Guide_Link_Rewrites_Relative_To_Current_Page()
    {
        var result = LinkRewriter.Rewrite(
            "getting-started.md#prerequisites",
            "docs/guide/index.md",
            "guide/index.html",
            PageMap);

        Assert.Equal("getting-started.html#prerequisites", result);
    }

    [Fact]
    public void Index_Directory_Link_Rewrites_To_Index_Page()
    {
        var result = LinkRewriter.Rewrite(
            "docs/guide/",
            "README.md",
            "index.html",
            PageMap);

        Assert.Equal("guide/index.html", result);
    }

    [Fact]
    public void External_Special_Mailto_And_Hash_Links_Are_Unchanged()
    {
        Assert.Equal("https://example.com/a", LinkRewriter.Rewrite("https://example.com/a", "docs/auth.md", "docs/auth.html", PageMap));
        Assert.Equal("//cdn.example.com/x", LinkRewriter.Rewrite("//cdn.example.com/x", "docs/auth.md", "docs/auth.html", PageMap));
        Assert.Equal("mailto:a@example.com", LinkRewriter.Rewrite("mailto:a@example.com", "docs/auth.md", "docs/auth.html", PageMap));
        Assert.Equal("#section", LinkRewriter.Rewrite("#section", "docs/auth.md", "docs/auth.html", PageMap));
        Assert.True(LinkRewriter.IsExternalOrSpecial("tel:+123"));
        Assert.True(LinkRewriter.IsExternalOrSpecial("data:text/plain,hi"));
        Assert.False(LinkRewriter.IsExternalOrSpecial("docs/auth.md"));
    }

    [Fact]
    public void Unknown_Relative_Link_Is_Left_For_The_Broken_Link_Check()
    {
        var result = LinkRewriter.Rewrite("mermaid/diagram", "docs/auth.md", "docs/auth.html", PageMap, repositoryRoot: Path.GetTempPath());

        Assert.Equal("mermaid/diagram", result);
    }

    [Fact]
    public void Existing_Repository_File_Links_To_GitHub_Blob_And_Directory_To_Tree()
    {
        var root = Path.Combine(Path.GetTempPath(), "elsie-docsgen-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(root, "samples", "Demo"));
        try
        {
            File.WriteAllText(Path.Combine(root, "samples", "Demo", "Program.cs"), "// demo");
            File.WriteAllText(Path.Combine(root, "CHANGELOG.md"), "# Changelog");

            var file = LinkRewriter.Rewrite(
                "../../samples/Demo/Program.cs#L1",
                "docs/guide/security.md",
                "guide/security.html",
                PageMap,
                root);
            var dir = LinkRewriter.Rewrite(
                "../../samples/Demo",
                "docs/guide/security.md",
                "guide/security.html",
                PageMap,
                root);
            var changelog = LinkRewriter.Rewrite("../CHANGELOG.md", "docs/getting-started.md", "docs/getting-started.html", PageMap, root);

            Assert.Equal("https://github.com/WavestormSoftware/Elsie/blob/main/samples/Demo/Program.cs#L1", file);
            Assert.Equal("https://github.com/WavestormSoftware/Elsie/tree/main/samples/Demo", dir);
            Assert.Equal("https://github.com/WavestormSoftware/Elsie/blob/main/CHANGELOG.md", changelog);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Theory]
    [InlineData("api/type/elsie/elsieresult.html", "guide/security.html", "../../../guide/security.html")]
    [InlineData("guide/security.html", "guide/index.html", "index.html")]
    [InlineData("api/index.html", "index.html", "../index.html")]
    [InlineData("index.html", "index.html", "index.html")]
    public void RelativeUrl_Computes_Expected_Paths(string from, string to, string expected)
    {
        Assert.Equal(expected, LinkRewriter.RelativeUrl(from, to));
    }

    [Theory]
    [InlineData("docs/../samples/./Demo//Program.cs", "samples/Demo/Program.cs")]
    [InlineData("..\\..\\samples\\Demo", "samples/Demo")]
    [InlineData("../outside", "outside")]
    [InlineData("", "")]
    public void NormalizeRepoPath_Resolves_Dots_And_Backslashes(string input, string expected)
    {
        Assert.Equal(expected, LinkRewriter.NormalizeRepoPath(input));
    }
}
