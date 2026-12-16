using System.Reflection;
using System.Text.RegularExpressions;
using Elsie.DocsGen;
using Xunit;

namespace Elsie.DocsGen.Tests;

public sealed partial class AgentsDocTests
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

    [Fact]
    public void Agent_entry_files_exist_and_point_to_agents_md()
    {
        var root = FindRepositoryRoot();
        var agentsPath = Path.Combine(root, "AGENTS.md");
        var agents = File.ReadAllText(agentsPath);
        var claude = File.ReadAllText(Path.Combine(root, "CLAUDE.md"));
        var copilot = File.ReadAllText(Path.Combine(root, ".github", "copilot-instructions.md"));

        Assert.Contains("## The 15 rules", agents, StringComparison.Ordinal);
        Assert.Contains("## Project layout", agents, StringComparison.Ordinal);
        Assert.Contains("## Exact commands", agents, StringComparison.Ordinal);
        Assert.Contains("dotnet build", agents, StringComparison.Ordinal);
        Assert.Contains("dotnet test", agents, StringComparison.Ordinal);
        Assert.Contains("elsie dev", agents, StringComparison.Ordinal);
        Assert.Contains("elsie routes", agents, StringComparison.Ordinal);
        Assert.Contains("docs/guide/", agents, StringComparison.Ordinal);
        Assert.Contains("Common mistakes and the correct code", agents, StringComparison.Ordinal);
        Assert.Contains("AGENTS.md", claude, StringComparison.Ordinal);
        Assert.Contains("ASP.NET", claude, StringComparison.Ordinal);
        Assert.Contains("AGENTS.md", copilot, StringComparison.Ordinal);
        Assert.Contains("ASP.NET", copilot, StringComparison.Ordinal);
        Assert.True(claude.Length < 1200, "CLAUDE.md should stay a thin pointer to AGENTS.md.");
        Assert.True(copilot.Length < 1200, "copilot-instructions.md should stay a thin pointer to AGENTS.md.");
    }

    [Fact]
    public void Agents_md_only_mentions_apis_that_exist_in_built_assemblies()
    {
        var root = FindRepositoryRoot();
        var text = File.ReadAllText(Path.Combine(root, "AGENTS.md"));
        var model = AllModel.Value;

        var typeNames = new HashSet<string>(StringComparer.Ordinal);
        foreach (var type in model.Types)
        {
            typeNames.Add(type.Name);
            typeNames.Add(type.DisplayName);
            typeNames.Add(type.FullName);
            var simpleDisplay = type.DisplayName.Split('.').Last();
            typeNames.Add(simpleDisplay);
        }

        var methodNames = new HashSet<string>(
            model.Types.SelectMany(type => type.Members).Select(member => member.Name),
            StringComparer.Ordinal);

        var unknown = new SortedSet<string>(StringComparer.Ordinal);

        foreach (Match match in TypeIdentifierRegex().Matches(text))
        {
            var identifier = match.Value;
            if (!typeNames.Contains(identifier) && !methodNames.Contains(identifier))
            {
                unknown.Add(identifier);
            }
        }

        foreach (Match match in MemberReferenceRegex().Matches(text))
        {
            var typeName = match.Groups[1].Value;
            var memberName = match.Groups[2].Value;
            var apiType = model.Types.FirstOrDefault(type =>
                string.Equals(type.Name, typeName, StringComparison.Ordinal)
                || string.Equals(type.DisplayName, typeName, StringComparison.Ordinal)
                || string.Equals(type.FullName, typeName, StringComparison.Ordinal));
            if (apiType is null)
            {
                unknown.Add(typeName + "." + memberName + " (type)");
                continue;
            }

            var flags = BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.FlattenHierarchy;
            var members = apiType.Type.GetMember(memberName, flags);
            if (members.Length == 0 && apiType.Members.All(member => !string.Equals(member.Name, memberName, StringComparison.Ordinal)))
            {
                unknown.Add(typeName + "." + memberName + " (member)");
            }
        }

        foreach (Match match in AttributeReferenceRegex().Matches(text))
        {
            var attribute = match.Groups[1].Value;
            if (!typeNames.Contains(attribute) && !typeNames.Contains(attribute + "Attribute"))
            {
                unknown.Add("[" + attribute + "]");
            }
        }

        Assert.True(
            unknown.Count == 0,
            "AGENTS.md mentions API names that do not exist in the built assemblies: " + string.Join(", ", unknown));
    }

    [GeneratedRegex(@"\b(?:AddElsie[A-Z][A-Za-z0-9_]*|Elsie[A-Z][A-Za-z0-9_]*)\b")]
    private static partial Regex TypeIdentifierRegex();

    [GeneratedRegex(@"\b((?:Elsie[A-Z][A-Za-z0-9_]*))\.([A-Z][A-Za-z0-9_]*)\b")]
    private static partial Regex MemberReferenceRegex();

    [GeneratedRegex(@"\[((?:From[A-Z][A-Za-z0-9_]*)|AsParameters)\]")]
    private static partial Regex AttributeReferenceRegex();
}
