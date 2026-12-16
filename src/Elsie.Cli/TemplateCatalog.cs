using System.Reflection;
using System.Text;

namespace Elsie.Cli;

internal sealed record TemplateFile(string RelativePath, byte[] Content);

internal sealed record ProjectTemplate(string Name, IReadOnlyList<TemplateFile> Files)
{
    public string ProjectFile => Files.Single(f => f.RelativePath.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase)).RelativePath;
}

internal static class TemplateCatalog
{
    private const string Prefix = "Elsie.Cli.Templates.";
    private static readonly Lazy<IReadOnlyDictionary<string, ProjectTemplate>> s_templates = new(Load);

    public static IReadOnlyCollection<string> Names => s_templates.Value.Keys.OrderBy(static n => n, StringComparer.Ordinal).ToArray();

    public static bool TryGet(string name, out ProjectTemplate template) =>
        s_templates.Value.TryGetValue(name, out template!);

    public static ProjectTemplate Get(string name)
    {
        if (!TryGet(name, out var template))
        {
            throw new InvalidOperationException($"Unknown template '{name}'. Available: {string.Join(", ", Names)}");
        }

        return template;
    }

    private static readonly string[] s_knownNames = ["elsie-api", "elsie"];

    private static IReadOnlyDictionary<string, ProjectTemplate> Load()
    {
        var assembly = typeof(TemplateCatalog).Assembly;
        var files = new Dictionary<string, List<TemplateFile>>(StringComparer.OrdinalIgnoreCase);

        foreach (var resourceName in assembly.GetManifestResourceNames())
        {
            if (!resourceName.StartsWith(Prefix, StringComparison.Ordinal))
            {
                continue;
            }

            var templateName = s_knownNames.FirstOrDefault(
                name => resourceName.StartsWith($"{Prefix}{name}.", StringComparison.Ordinal));
            if (templateName is null)
            {
                continue;
            }

            var relativePath = resourceName[(Prefix.Length + templateName.Length + 1)..].Replace('\\', '/');
            if (relativePath.Length == 0)
            {
                continue;
            }

            using var stream = assembly.GetManifestResourceStream(resourceName)
                ?? throw new InvalidOperationException($"Missing embedded template resource '{resourceName}'.");
            using var memory = new MemoryStream();
            stream.CopyTo(memory);

            if (!files.TryGetValue(templateName, out var list))
            {
                list = [];
                files[templateName] = list;
            }

            list.Add(new TemplateFile(relativePath, memory.ToArray()));
        }

        var result = new Dictionary<string, ProjectTemplate>(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, list) in files)
        {
            list.Sort(static (a, b) => string.CompareOrdinal(a.RelativePath, b.RelativePath));
            result[name] = new ProjectTemplate(name, list);
        }

        return result;
    }

    public static string ReadText(TemplateFile file) => Encoding.UTF8.GetString(file.Content);
}
