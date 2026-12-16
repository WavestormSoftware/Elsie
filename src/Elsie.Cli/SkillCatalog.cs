using System.Reflection;

namespace Elsie.Cli;

internal sealed record SkillFile(string RelativePath, byte[] Content);

internal static class SkillCatalog
{
    private const string Prefix = "Elsie.Cli.Skills.";
    private static readonly Lazy<IReadOnlyList<SkillFile>> s_files = new(Load);

    public static IReadOnlyList<SkillFile> Files => s_files.Value;

    public static string ReadText(SkillFile file) => TemplateCatalog.ReadText(new TemplateFile(file.RelativePath, file.Content));

    private static IReadOnlyList<SkillFile> Load()
    {
        var assembly = typeof(SkillCatalog).Assembly;
        var files = new List<SkillFile>();
        foreach (var resourceName in assembly.GetManifestResourceNames().OrderBy(name => name, StringComparer.Ordinal))
        {
            if (!resourceName.StartsWith(Prefix, StringComparison.Ordinal))
            {
                continue;
            }

            var relativePath = resourceName[Prefix.Length..].Replace('\\', '/');
            if (relativePath.Length == 0)
            {
                continue;
            }

            using var stream = assembly.GetManifestResourceStream(resourceName)
                ?? throw new InvalidOperationException($"Missing embedded skill resource '{resourceName}'.");
            using var memory = new MemoryStream();
            stream.CopyTo(memory);
            files.Add(new SkillFile(relativePath, memory.ToArray()));
        }

        if (files.Count == 0)
        {
            throw new InvalidOperationException("The Elsie CLI package does not contain the embedded coding-agent skill files.");
        }

        files.Sort(static (a, b) => StringComparer.Ordinal.Compare(a.RelativePath, b.RelativePath));
        return files;
    }
}
