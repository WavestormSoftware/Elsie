namespace Elsie.Cli;

internal static class SkillCommand
{
    public const string DefaultRelativeTarget = ".claude/skills/elsie";

    public static int Run(
        SkillCommandOptions options,
        string workingDirectory,
        TextWriter output,
        TextWriter error)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(error);

        var targetDirectory = string.IsNullOrWhiteSpace(options.Output)
            ? Path.Combine(workingDirectory, ".claude", "skills", "elsie")
            : Path.GetFullPath(options.Output, workingDirectory);

        if (File.Exists(targetDirectory))
        {
            error.WriteLine($"Error: skill target '{targetDirectory}' is a file, not a folder.");
            return 1;
        }

        if (Directory.Exists(targetDirectory)
            && Directory.EnumerateFileSystemEntries(targetDirectory).Any()
            && !options.Force)
        {
            error.WriteLine(
                $"Error: skill target '{targetDirectory}' already exists and is not empty. Use --force to overwrite it.");
            return 1;
        }

        var files = SkillCatalog.Files;
        Directory.CreateDirectory(targetDirectory);
        foreach (var file in files)
        {
            var destination = Path.Combine(targetDirectory, file.RelativePath.Replace('/', Path.DirectorySeparatorChar));
            var parent = Path.GetDirectoryName(destination);
            if (!string.IsNullOrEmpty(parent))
            {
                Directory.CreateDirectory(parent);
            }

            File.WriteAllBytes(destination, file.Content);
        }

        var relativeTarget = Path.GetRelativePath(workingDirectory, targetDirectory);
        output.WriteLine($"Installed the Elsie coding-agent skill ({files.Count} files) at {targetDirectory}.");
        output.WriteLine($"Use it from this folder ({relativeTarget}) with Claude Code, Codex, or Antigravity, or point your agent at SKILL.md.");
        output.WriteLine("The skill includes SKILL.md, references/ for routing, views, data, security, testing, and deploy, and checklist.md.");
        return 0;
    }
}
