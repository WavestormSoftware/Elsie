using Elsie.DocsGen;
using Xunit;

namespace Elsie.DocsGen.Tests;

public sealed class MarkdownTests
{
    [Fact]
    public void Render_Empty_Input_Returns_Empty()
    {
        var renderer = new MarkdownRenderer();

        Assert.Equal(string.Empty, renderer.Render(string.Empty));
        Assert.Equal(string.Empty, renderer.Render("   \n\n"));
    }

    [Fact]
    public void Render_Strips_Utf8_Bom_And_Normalizes_Crlf()
    {
        var renderer = new MarkdownRenderer();

        var html = renderer.Render("\uFEFF# Title\r\n\r\nHello\r\nworld\r\n");

        Assert.Contains("<h1 id=\"title\">", html);
        Assert.Contains("<p>Hello\nworld</p>", html);
        Assert.DoesNotContain("\r", html);
    }

    [Fact]
    public void Headings_Support_Duplicates_Incrementing_Ids_And_Setext()
    {
        var renderer = new MarkdownRenderer();

        var html = renderer.Render("# Same\n\n## Same\n\nSetext\n======\n\nTiny\n----\n\n### With `code` & <tag>\n");

        Assert.Contains("id=\"same\"", html);
        Assert.Contains("id=\"same-2\"", html);
        Assert.Contains("<h1 id=\"setext\">", html);
        Assert.Contains("<h2 id=\"tiny\">", html);
        Assert.Contains("<h3 id=\"with-code\">", html);
        Assert.Contains("aria-label=\"Link to this section\"", html);
    }

    [Fact]
    public void Fenced_Code_Blocks_Escape_Html_Preserve_Markdown_And_Add_Copy_Button()
    {
        var renderer = new MarkdownRenderer();
        var markdown = """
            ```csharp
            var x = a < b && c > d;
            **not bold** [not a link](https://example.com)
            ```
            """;

        var html = renderer.Render(markdown);

        Assert.Contains("data-lang=\"csharp\"", html);
        Assert.Contains("class=\"language-csharp\"", html);
        Assert.Contains("class=\"code-copy\"", html);
        Assert.Contains("var x = a &lt; b &amp;&amp; c &gt; d;", html);
        Assert.Contains("**not bold** [not a link](https://example.com)", html);
        Assert.DoesNotContain("<strong>", html);
        Assert.DoesNotContain("<a href=\"https://example.com\">", html);
    }

    [Fact]
    public void Longer_Fence_Allows_Shorter_Fences_Inside_And_Unclosed_Fence_Renders()
    {
        var renderer = new MarkdownRenderer();

        var nested = renderer.Render("````markdown\n```csharp\nvar x = 1;\n```\n````\n");
        Assert.Contains("language-markdown", nested);
        Assert.Contains("```csharp\nvar x = 1;\n```", nested);
        Assert.DoesNotContain("language-csharp", nested);

        var unclosed = renderer.Render("```json\n{\"a\":1}\n");
        Assert.Contains("{&quot;a&quot;:1}", unclosed);
    }

    [Fact]
    public void Inline_Code_Ignores_Emphasis_And_Escapes_Html()
    {
        var renderer = new MarkdownRenderer();

        var html = renderer.Render("Use `<b>*x*</b>` and `` `ticks` `` here.");

        Assert.Contains("<code>&lt;b&gt;*x*&lt;/b&gt;</code>", html);
        Assert.Contains("<code>`ticks`</code>", html);
        Assert.DoesNotContain("<b>", html);
        Assert.DoesNotContain("<em>", html);
    }

    [Fact]
    public void Inline_Text_Escapes_Html_But_Preserves_Entities()
    {
        var renderer = new MarkdownRenderer();

        var html = renderer.Render("A & B < C > D &amp; E");

        Assert.Contains("A &amp; B &lt; C &gt; D &amp; E", html);
    }

    [Fact]
    public void Links_And_Images_Use_Rewrite_Callback_And_Escape_Attributes()
    {
        var rewritten = new List<string>();
        var renderer = new MarkdownRenderer(link =>
        {
            rewritten.Add(link);
            return "/site/" + link;
        });

        var html = renderer.Render("See [the guide](docs/guide.md \"Guide & more\") and ![alt *text*](img.png).");

        Assert.Contains("<a href=\"/site/docs/guide.md\" title=\"Guide &amp; more\">the guide</a>", html);
        Assert.Contains("<img src=\"/site/img.png\" alt=\"alt text\" loading=\"lazy\">", html);
        Assert.Equal(["docs/guide.md", "img.png"], rewritten);
    }

    [Fact]
    public void Autolinks_And_Emphasis_Work()
    {
        var renderer = new MarkdownRenderer();

        var html = renderer.Render("Visit <https://example.com> for **bold**, *em*, and ~~gone~~.");

        Assert.Contains("<a href=\"https://example.com\">https://example.com</a>", html);
        Assert.Contains("<strong>bold</strong>", html);
        Assert.Contains("<em>em</em>", html);
        Assert.Contains("<del>gone</del>", html);
    }

    [Fact]
    public void Tables_Render_Header_Alignment_And_Inline_Markup()
    {
        var renderer = new MarkdownRenderer();
        var markdown = """
            | Name | Value |
            | :--- | ---: |
            | **a** | `x|y` |
            """;

        var html = renderer.Render(markdown);

        Assert.Contains("<div class=\"table-wrap\"><table><thead><tr>", html);
        Assert.Contains("<th style=\"text-align:left\">Name</th>", html);
        Assert.Contains("<th style=\"text-align:right\">Value</th>", html);
        Assert.Contains("<td style=\"text-align:left\"><strong>a</strong></td>", html);
        Assert.Contains("<td style=\"text-align:right\"><code>x|y</code></td>", html);
    }

    [Fact]
    public void Lists_Render_Ordered_Unordered_Task_And_Nested_Items()
    {
        var renderer = new MarkdownRenderer();
        var markdown = """
            - [ ] todo
            - [x] done
              - nested

            1. first
            2. second
            """;

        var html = renderer.Render(markdown);

        Assert.Contains("<ul>", html);
        Assert.Contains("<ol>", html);
        Assert.Contains("aria-label=\"Incomplete\">☐</span> todo", html);
        Assert.Contains("aria-label=\"Complete\">☑</span> done", html);
        Assert.Contains("<li>nested</li>", html);
        Assert.Contains("<li>first</li>", html);
        Assert.Contains("<li>second</li>", html);
    }

    [Fact]
    public void Blockquotes_Use_Recursive_Block_Rendering_And_Hard_Breaks_Work()
    {
        var renderer = new MarkdownRenderer();

        var html = renderer.Render("> quoted **text**\n\nline one  \nline two");

        Assert.Contains("<blockquote>", html);
        Assert.Contains("<p>quoted <strong>text</strong></p>", html);
        Assert.Contains("<br>\nline two", html);
    }

    [Fact]
    public void ExtractTitle_Ignores_Fenced_Headings_And_Strips_Inline_Markup()
    {
        var markdown = """
            ```markdown
            # Not the title
            ```

            # Elsie `guide` **v1**
            """;

        Assert.Equal("Elsie guide v1", MarkdownRenderer.ExtractTitle(markdown, "fallback"));
        Assert.Equal("fallback", MarkdownRenderer.ExtractTitle("## Only h2", "fallback"));
        Assert.Equal("fallback", MarkdownRenderer.ExtractTitle("", "fallback"));
    }

    [Fact]
    public void ExtractDescription_Returns_First_Paragraph_And_Truncates()
    {
        var markdown = """
            # Title

            ## What you will learn

            First line of the paragraph with `code` and **bold**.
            Second line.

            Later paragraph.
            """;

        Assert.Equal("First line of the paragraph with code and bold. Second line.", MarkdownRenderer.ExtractDescription(markdown));
        Assert.EndsWith("…", MarkdownRenderer.ExtractDescription("A very long paragraph that needs truncation.", maxLength: 20));
    }

    [Theory]
    [InlineData("Hello, World!", "hello-world")]
    [InlineData("  spaces  and--dashes  ", "spaces-and-dashes")]
    [InlineData("!!!", "section")]
    [InlineData("", "section")]
    public void Slugify_Produces_Stable_Ids(string input, string expected)
    {
        Assert.Equal(expected, MarkdownRenderer.Slugify(input));
    }
}
