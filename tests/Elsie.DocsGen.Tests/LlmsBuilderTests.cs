using Elsie.DocsGen;
using Xunit;

namespace Elsie.DocsGen.Tests;

public sealed class LlmsBuilderTests
{
    private static readonly Lazy<ApiModel> AllModel = new(LoadAllModel);

    private static string FindRepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "Elsie.sln")))
            {
                return directory.FullName;
            }

            directory = directory.Parent;
        }

        throw new InvalidOperationException("Could not find Elsie.sln from " + AppContext.BaseDirectory);
    }

    private static ApiModel LoadAllModel()
    {
        var root = FindRepositoryRoot();
        var assemblies = ApiModel.DiscoverAssemblies(root, "Release");
        Assert.NotEmpty(assemblies);
        return ApiModel.Build(assemblies, ApiModel.DiscoverProbeDirectories(root, "Release"));
    }

    private static IReadOnlyList<LlmsPage> GuidePages() =>
    [
        new LlmsPage(
            "Guide index",
            "guide/index.html",
            "docs/guide/index.md",
            "Start here and follow the guide in order.",
            "# Guide index\n\nFollow the guide in order.\n"),
        new LlmsPage(
            "Routing and handlers",
            "guide/routing-and-handlers.html",
            "docs/guide/routing-and-handlers.md",
            "Put routes in an ElsieModule or map them directly on the app.",
            "# Routing and handlers\n\nPut routes in an `ElsieModule`.\n"),
    ];

    private static IReadOnlyList<LlmsPage> DocsPages() =>
    [
        new LlmsPage(
            "MCP server",
            "docs/mcp.html",
            "docs/mcp.md",
            "Connect coding agents to Elsie with MCP or the skill file.",
            "# MCP server\n\nRun `elsie-mcp --print-config`.\n"),
    ];

    [Fact]
    public void Short_index_has_description_sections_and_one_line_entries()
    {
        var text = LlmsBuilder.BuildShort(GuidePages(), DocsPages(), AllModel.Value, LlmsBuilder.ReadVersion(FindRepositoryRoot()));

        Assert.StartsWith("# Elsie\n\n> ", text, StringComparison.Ordinal);
        Assert.Contains("\n## Guide\n", text, StringComparison.Ordinal);
        Assert.Contains("\n## Reference\n", text, StringComparison.Ordinal);
        Assert.Contains("\n## API\n", text, StringComparison.Ordinal);
        Assert.Contains("- [Guide index](guide/index.html): Start here and follow the guide in order.\n", text, StringComparison.Ordinal);
        Assert.Contains("- [Routing and handlers](guide/routing-and-handlers.html): Put routes in an ElsieModule", text, StringComparison.Ordinal);
        Assert.Contains("- [MCP server](docs/mcp.html): Connect coding agents", text, StringComparison.Ordinal);
        Assert.Contains("- [API reference](api/index.html): All ", text, StringComparison.Ordinal);
        Assert.Contains("](api/namespace/elsie.html): ", text, StringComparison.Ordinal);
        Assert.DoesNotContain("<", text, StringComparison.Ordinal);
        Assert.All(text.Split('\n').Where(line => line.StartsWith("- [", StringComparison.Ordinal)), line =>
        {
            Assert.Contains("](", line, StringComparison.Ordinal);
            Assert.Equal(1, line.Split(':').Length - 1 == 0 ? 1 : line.Split("): ").Length - 1);
        });
    }

    [Fact]
    public void Full_text_has_toc_source_paths_reading_order_and_api_index()
    {
        var version = LlmsBuilder.ReadVersion(FindRepositoryRoot());
        var text = LlmsBuilder.BuildFull(GuidePages(), DocsPages(), AllModel.Value, version);
        var textAgain = LlmsBuilder.BuildFull(GuidePages(), DocsPages(), AllModel.Value, version);

        Assert.Equal(text, textAgain);
        Assert.StartsWith("# Elsie documentation\n\n> ", text, StringComparison.Ordinal);
        Assert.Contains("Version: " + version, text, StringComparison.Ordinal);
        Assert.Contains("## Table of contents", text, StringComparison.Ordinal);
        Assert.True(text.IndexOf("## Table of contents", StringComparison.Ordinal) < text.IndexOf("## Guide", StringComparison.Ordinal));
        Assert.True(text.IndexOf("## Guide", StringComparison.Ordinal) < text.IndexOf("## Reference docs", StringComparison.Ordinal));
        Assert.True(text.IndexOf("## Reference docs", StringComparison.Ordinal) < text.IndexOf("## API index", StringComparison.Ordinal));
        Assert.Contains("- Guide index — docs/guide/index.md", text, StringComparison.Ordinal);
        Assert.Contains("- Routing and handlers — docs/guide/routing-and-handlers.md", text, StringComparison.Ordinal);
        Assert.Contains("- MCP server — docs/mcp.md", text, StringComparison.Ordinal);
        Assert.Contains("Source: docs/guide/index.md", text, StringComparison.Ordinal);
        Assert.Contains("Source: docs/guide/routing-and-handlers.md", text, StringComparison.Ordinal);
        Assert.Contains("Source: docs/mcp.md", text, StringComparison.Ordinal);
        Assert.Contains("# Routing and handlers\n\nPut routes in an `ElsieModule`.", text, StringComparison.Ordinal);
        Assert.Contains("### Elsie\n", text, StringComparison.Ordinal);
        Assert.Contains("- ElsieResult (class) — ", text, StringComparison.Ordinal);
        Assert.DoesNotContain("<!DOCTYPE", text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("<nav", text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("<html", text, StringComparison.OrdinalIgnoreCase);
        Assert.EndsWith("\n", text, StringComparison.Ordinal);
        Assert.DoesNotContain("\r", text, StringComparison.Ordinal);
    }

    [Fact]
    public void Mcp_data_contains_types_signatures_members_and_is_deterministic()
    {
        var version = LlmsBuilder.ReadVersion(FindRepositoryRoot());
        var data = McpDataBuilder.Build(AllModel.Value, version);
        var json = McpDataBuilder.Serialize(data);
        var jsonAgain = McpDataBuilder.Serialize(McpDataBuilder.Build(AllModel.Value, version));

        Assert.Equal(json, jsonAgain);
        Assert.Equal(version, data.Version);
        Assert.True(data.Types.Count >= 250);
        Assert.DoesNotContain("\r", json, StringComparison.Ordinal);
        Assert.Contains("\"version\":\"0.6.0-beta.1\"", json, StringComparison.Ordinal);

        var app = Assert.Single(data.Types, type => type.FullName == "Elsie.Web.ElsieApp");
        Assert.Equal("Elsie.Web", app.Namespace);
        Assert.Contains("ElsieApp", app.Signature, StringComparison.Ordinal);
        Assert.False(string.IsNullOrWhiteSpace(app.Summary));
        Assert.Contains(app.Members, member => member.Name == "Create" && member.Signature.Contains("ElsieApp Create(", StringComparison.Ordinal));

        var result = Assert.Single(data.Types, type => type.FullName == "Elsie.ElsieResult");
        var jsonMember = result.Members.First(member => member.Name == "Json" && member.Kind == "method");
        Assert.False(string.IsNullOrWhiteSpace(jsonMember.Summary));
        Assert.NotEmpty(jsonMember.Parameters);
        Assert.Contains(jsonMember.Parameters, parameter => parameter.Name == "value" && !string.IsNullOrWhiteSpace(parameter.Type));
    }
}
