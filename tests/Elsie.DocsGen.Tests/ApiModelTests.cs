using System.Text.Json;
using Elsie.DocsGen;
using Xunit;

namespace Elsie.DocsGen.Tests;

public sealed class ApiModelTests
{
    private static readonly Lazy<ApiModel> CoreModel = new(LoadCoreModel);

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

    private static ApiModel LoadCoreModel()
    {
        var root = FindRepositoryRoot();
        var assemblyPath = Path.Combine(root, "src", "Elsie.Core", "bin", "Release", "net10.0", "Elsie.dll");
        Assert.True(File.Exists(assemblyPath), $"Expected a Release build at {assemblyPath}. Build Elsie.sln -c Release first.");
        return ApiModel.Build([assemblyPath], ApiModel.DiscoverProbeDirectories(root));
    }

    [Fact]
    public void Real_Assembly_Builds_Model_With_Zero_Missing_Docs()
    {
        var model = CoreModel.Value;

        Assert.NotEmpty(model.Types);
        Assert.NotEmpty(model.Namespaces);
        Assert.Empty(model.MissingDocs);
        Assert.Contains(model.Namespaces, ns => ns.Name == "Elsie");
    }

    [Fact]
    public void Public_Type_Page_Contains_Signature_Members_Parameters_Returns_And_Links()
    {
        var model = CoreModel.Value;
        var apiType = model.FindTypeByName("Elsie.ElsieResult");
        Assert.NotNull(apiType);
        Assert.Equal("api/type/elsie/elsieresult.html", apiType.PagePath);
        Assert.NotNull(apiType.Doc);
        Assert.True(apiType.Doc.HasSummary);

        var html = ApiRenderer.RenderTypePage(model, apiType, apiType.PagePath);

        Assert.Contains("<h1>ElsieResult</h1>", html);
        Assert.Contains("class=\"api-declaration\"", html);
        Assert.Contains("<h2>Properties</h2>", html);
        Assert.Contains("<h2>Methods</h2>", html);
        Assert.Contains("Parameters", html);
        Assert.Contains("Returns", html);

        var member = apiType.Members.First(m => m.Name == "Json" && m.Kind == ApiMemberKind.Method);
        Assert.StartsWith("member-", member.Anchor);
        Assert.Contains($"id=\"{member.Anchor}\"", html);
        Assert.Contains(member.Anchor, html);

        // Internal type links resolve relative to the type page; Microsoft types go to learn.microsoft.com.
        Assert.Contains("href=\"../../namespace/elsie.html\"", html);
        Assert.Contains("class=\"type-link external\" href=\"https://learn.microsoft.com/dotnet/api/system.string\"", html);
        Assert.DoesNotContain("href=\"https://learn.microsoft.com/dotnet/api/elsie", html);
    }

    [Fact]
    public void Member_Lookup_By_XmlDocId_Finds_Type_And_Anchor()
    {
        var model = CoreModel.Value;
        var apiType = model.FindTypeByName("Elsie.ElsieResult");
        Assert.NotNull(apiType);
        var member = apiType.Members.First(m => m.Name == "Problem" && m.Kind == ApiMemberKind.Method);

        Assert.True(model.TryFindMember(member.XmlDocId, out var foundType, out var foundMember));
        Assert.Same(apiType, foundType);
        Assert.Same(member, foundMember);
        Assert.Equal("api/type/elsie/elsieresult.html", apiType.PagePath);
        Assert.Equal(apiType.PagePath, ApiPaths.TypePage(apiType.Namespace, "ElsieResult"));
    }

    [Fact]
    public void Namespace_Page_Lists_Types_With_Working_Relative_Links()
    {
        var model = CoreModel.Value;
        var apiNamespace = Assert.Single(model.Namespaces, ns => ns.Name == "Elsie");
        Assert.Equal("api/namespace/elsie.html", apiNamespace.PagePath);

        var html = ApiRenderer.RenderNamespacePage(model, apiNamespace, apiNamespace.PagePath);

        Assert.Contains("<h1>Elsie</h1>", html);
        Assert.Contains("href=\"../type/elsie/elsieresult.html\"", html);
    }

    [Fact]
    public void Missing_Xml_Docs_Are_Reported_For_Undocumented_Public_Types()
    {
        // The generator project does not emit an XML documentation file beside its assembly.
        var model = ApiModel.BuildFromAssembly(typeof(MarkdownRenderer).Assembly);

        Assert.NotEmpty(model.MissingDocs);
        Assert.Contains(model.MissingDocs, entry => entry.Contains("MarkdownRenderer", StringComparison.Ordinal));
    }

    [Fact]
    public void Search_Index_Has_Stable_Shape_And_Is_Sorted()
    {
        var model = CoreModel.Value;
        var entries = SearchIndexBuilder.Build(model);

        Assert.NotEmpty(entries);
        Assert.Equal(entries.Select(e => e.FullName).OrderBy(name => name, StringComparer.Ordinal), entries.Select(e => e.FullName));

        var result = Assert.Single(entries, e => e.FullName == "Elsie.ElsieResult");
        Assert.Equal("ElsieResult", result.Name);
        Assert.Equal("Elsie", result.Namespace);
        Assert.Equal("class", result.Kind);
        Assert.Equal("api/type/elsie/elsieresult.html", result.Url);
        Assert.False(string.IsNullOrWhiteSpace(result.Summary));

        Assert.All(entries, entry =>
        {
            Assert.False(string.IsNullOrWhiteSpace(entry.Name));
            Assert.False(string.IsNullOrWhiteSpace(entry.Namespace));
            Assert.False(string.IsNullOrWhiteSpace(entry.Kind));
            Assert.StartsWith("api/type/", entry.Url, StringComparison.Ordinal);
            Assert.EndsWith(".html", entry.Url, StringComparison.Ordinal);
        });

        var json = JsonSerializer.Serialize(entries, new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase });
        using var document = JsonDocument.Parse(json);
        var first = document.RootElement[0];
        foreach (var property in new[] { "name", "fullName", "namespace", "kind", "summary", "url" })
        {
            Assert.True(first.TryGetProperty(property, out _), $"Search index JSON is missing '{property}'.");
        }
    }

    [Fact]
    public void Microsoft_Type_Detection_And_Learn_Urls()
    {
        Assert.True(ApiModel.IsMicrosoftType(typeof(string)));
        Assert.True(ApiModel.IsMicrosoftType(typeof(System.Threading.CancellationToken)));
        Assert.False(ApiModel.IsMicrosoftType(typeof(Elsie.DocsGen.ApiModel)));
        Assert.Equal("https://learn.microsoft.com/dotnet/api/system.string", ApiModel.LearnUrl(typeof(string)));
        Assert.Equal("https://learn.microsoft.com/dotnet/api/system.collections.generic.list-1", ApiModel.LearnUrl(typeof(List<>)));
    }
}
