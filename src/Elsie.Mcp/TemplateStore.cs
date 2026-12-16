using System.Reflection;
using System.Text;

namespace Elsie.Mcp;

internal sealed class TemplateFile
{
    public required string RelativePath { get; init; }
    public required string Content { get; init; }
}

internal sealed class TemplateDefinition
{
    public required string Name { get; init; }
    public required IReadOnlyList<TemplateFile> Files { get; init; }
}

internal sealed class TemplateStore
{
    private const string Prefix = "Elsie.Mcp.Templates.";
    private readonly Dictionary<string, TemplateDefinition> _templates;

    private TemplateStore(Dictionary<string, TemplateDefinition> templates)
    {
        _templates = templates;
    }

    public static TemplateStore Load(Assembly assembly)
    {
        var files = new Dictionary<string, List<TemplateFile>>(StringComparer.Ordinal);
        foreach (var resourceName in assembly.GetManifestResourceNames().OrderBy(name => name, StringComparer.Ordinal))
        {
            if (!resourceName.StartsWith(Prefix, StringComparison.Ordinal))
            {
                continue;
            }

            var remainder = resourceName[Prefix.Length..];
            string templateName;
            string relativePath;
            if (remainder.StartsWith("elsie-api.", StringComparison.Ordinal))
            {
                templateName = "elsie-api";
                relativePath = remainder["elsie-api.".Length..];
            }
            else if (remainder.StartsWith("elsie.", StringComparison.Ordinal))
            {
                templateName = "elsie";
                relativePath = remainder["elsie.".Length..];
            }
            else
            {
                continue;
            }

            relativePath = relativePath.Replace('\\', '/');
            if (relativePath.Length == 0 || relativePath.Contains(".template.config", StringComparison.Ordinal))
            {
                continue;
            }

            var content = ResourceReader.ReadText(assembly, resourceName);
            if (!files.TryGetValue(templateName, out var list))
            {
                list = [];
                files[templateName] = list;
            }

            list.Add(new TemplateFile { RelativePath = relativePath, Content = content });
        }

        var templates = new Dictionary<string, TemplateDefinition>(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, list) in files)
        {
            list.Sort((a, b) => StringComparer.Ordinal.Compare(a.RelativePath, b.RelativePath));
            templates[name] = new TemplateDefinition { Name = name, Files = list };
        }

        return new TemplateStore(templates);
    }

    public IReadOnlyCollection<string> Names => _templates.Keys.OrderBy(name => name, StringComparer.Ordinal).ToArray();

    public string Scaffold(string templateName, string appName)
    {
        if (!_templates.TryGetValue(templateName, out var template))
        {
            throw new ToolExecutionException($"Unknown template '{templateName}'. Choose 'elsie' or 'elsie-api'.");
        }

        if (ValidateName(appName) is { } nameError)
        {
            throw new ToolExecutionException(nameError);
        }

        var builder = new StringBuilder();
        builder.Append("# Scaffold: ").Append(template.Name).Append(" (").Append(appName).Append(")\n\n");
        builder.Append("These files are shown for you to create yourself. Nothing was written to disk.\n");
        builder.Append("The project folder is `./").Append(appName).Append("/`.\n\n");
        foreach (var file in template.Files)
        {
            var relativePath = file.RelativePath.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase)
                ? appName + ".csproj"
                : file.RelativePath;
            var language = LanguageFor(relativePath);
            builder.Append("## `").Append(relativePath).Append("`\n\n");
            builder.Append("```").Append(language).Append('\n');
            builder.Append(file.Content.TrimEnd('\n')).Append('\n');
            builder.Append("```\n\n");
        }

        builder.Append("Create these files under `./").Append(appName).Append("/`, then run `dotnet restore` and `elsie dev` (or `dotnet run`).\n");
        return builder.ToString();
    }

    public static string? ValidateName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return "App name is required. Use letters, digits, and underscores, starting with a letter or underscore.";
        }

        if (name.Length > 100)
        {
            return $"Invalid app name '{name}'. Use at most 100 characters.";
        }

        if (!(char.IsAsciiLetter(name[0]) || name[0] == '_'))
        {
            return $"Invalid app name '{name}'. Start with a letter or underscore.";
        }

        foreach (var ch in name)
        {
            if (!(char.IsAsciiLetterOrDigit(ch) || ch == '_'))
            {
                return $"Invalid app name '{name}'. Use only letters, digits, and underscores.";
            }
        }

        return null;
    }

    private static string LanguageFor(string path) =>
        Path.GetExtension(path).ToLowerInvariant() switch
        {
            ".cs" => "csharp",
            ".csproj" => "xml",
            ".json" => "json",
            ".md" => "markdown",
            ".liquid" => "liquid",
            _ => "text",
        };
}
