using Xunit;

namespace Elsie.Cli.Tests;

public class SkillCommandTests
{
    [Fact]
    public void Skill_catalog_contains_skill_references_and_checklist()
    {
        var paths = SkillCatalog.Files.Select(file => file.RelativePath).ToArray();

        Assert.Contains("SKILL.md", paths);
        Assert.Contains("checklist.md", paths);
        Assert.Contains("references/routing.md", paths);
        Assert.Contains("references/views.md", paths);
        Assert.Contains("references/data.md", paths);
        Assert.Contains("references/security.md", paths);
        Assert.Contains("references/testing.md", paths);
        Assert.Contains("references/deploy.md", paths);
        Assert.Contains("When to use this skill", SkillCatalog.ReadText(SkillCatalog.Files.Single(f => f.RelativePath == "SKILL.md")), StringComparison.Ordinal);
    }

    [Fact]
    public void Embedded_skill_matches_repository_skill_files()
    {
        var root = RepoRoot.Find();
        if (root is null)
        {
            return;
        }

        foreach (var file in SkillCatalog.Files)
        {
            var diskPath = Path.Combine(root, "skills", "elsie", file.RelativePath.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(diskPath), $"Missing skill file {diskPath}");
            Assert.Equal(File.ReadAllBytes(diskPath), file.Content);
        }
    }

    [Fact]
    public void Skill_copies_to_default_claude_skills_folder_with_clear_output()
    {
        using var temp = new TempDirectory();
        using var output = new StringWriter();
        using var error = new StringWriter();

        var exit = SkillCommand.Run(new SkillCommandOptions(null, Force: false), temp.Path, output, error);

        Assert.Equal(0, exit);
        Assert.Equal(string.Empty, error.ToString());
        var target = Path.Combine(temp.Path, ".claude", "skills", "elsie");
        Assert.True(File.Exists(Path.Combine(target, "SKILL.md")));
        Assert.True(File.Exists(Path.Combine(target, "checklist.md")));
        Assert.True(File.Exists(Path.Combine(target, "references", "routing.md")));
        Assert.True(File.Exists(Path.Combine(target, "references", "deploy.md")));
        Assert.Equal(
            SkillCatalog.ReadText(SkillCatalog.Files.Single(f => f.RelativePath == "SKILL.md")),
            File.ReadAllText(Path.Combine(target, "SKILL.md")));
        Assert.Contains("Installed the Elsie coding-agent skill", output.ToString(), StringComparison.Ordinal);
        Assert.Contains(target, output.ToString(), StringComparison.Ordinal);
        Assert.Contains("SKILL.md", output.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void Skill_refuses_non_empty_target_without_force()
    {
        using var temp = new TempDirectory();
        var target = Path.Combine(temp.Path, ".claude", "skills", "elsie");
        Directory.CreateDirectory(target);
        File.WriteAllText(Path.Combine(target, "keep.txt"), "keep");
        File.WriteAllText(Path.Combine(target, "SKILL.md"), "old");
        using var output = new StringWriter();
        using var error = new StringWriter();

        var exit = SkillCommand.Run(new SkillCommandOptions(null, Force: false), temp.Path, output, error);

        Assert.Equal(1, exit);
        Assert.Equal(string.Empty, output.ToString());
        Assert.Contains("already exists and is not empty", error.ToString(), StringComparison.Ordinal);
        Assert.Contains("--force", error.ToString(), StringComparison.Ordinal);
        Assert.Equal("old", File.ReadAllText(Path.Combine(target, "SKILL.md")));
        Assert.Equal("keep", File.ReadAllText(Path.Combine(target, "keep.txt")));
    }

    [Fact]
    public void Skill_force_overwrites_existing_files_and_reports_target()
    {
        using var temp = new TempDirectory();
        var target = Path.Combine(temp.Path, ".claude", "skills", "elsie");
        Directory.CreateDirectory(target);
        File.WriteAllText(Path.Combine(target, "keep.txt"), "keep");
        File.WriteAllText(Path.Combine(target, "SKILL.md"), "old");
        using var output = new StringWriter();
        using var error = new StringWriter();

        var exit = SkillCommand.Run(new SkillCommandOptions(null, Force: true), temp.Path, output, error);

        Assert.Equal(0, exit);
        Assert.Equal(string.Empty, error.ToString());
        Assert.Equal("keep", File.ReadAllText(Path.Combine(target, "keep.txt")));
        Assert.Equal(
            SkillCatalog.ReadText(SkillCatalog.Files.Single(f => f.RelativePath == "SKILL.md")),
            File.ReadAllText(Path.Combine(target, "SKILL.md")));
        Assert.Contains("Installed the Elsie coding-agent skill", output.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Skill_accepts_custom_output_directory()
    {
        using var temp = new TempDirectory();
        var custom = Path.Combine(temp.Path, "agent", "elsie-skill");
        using var output = new StringWriter();
        using var error = new StringWriter();

        var exit = await CliApplication.RunAsync(
            ["skill", custom],
            output,
            error,
            workingDirectory: temp.Path);

        Assert.Equal(0, exit);
        Assert.True(File.Exists(Path.Combine(custom, "SKILL.md")));
        Assert.True(File.Exists(Path.Combine(custom, "references", "security.md")));
        Assert.Contains(custom, output.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void Skill_rejects_target_that_is_a_file()
    {
        using var temp = new TempDirectory();
        var target = Path.Combine(temp.Path, "not-a-folder");
        File.WriteAllText(target, "file");
        using var output = new StringWriter();
        using var error = new StringWriter();

        var exit = SkillCommand.Run(new SkillCommandOptions(target, Force: true), temp.Path, output, error);

        Assert.Equal(1, exit);
        Assert.Contains("is a file, not a folder", error.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void Command_line_parses_skill_options()
    {
        var parsed = CommandLine.Parse(["skill", "--output", "custom/skills", "--force"]);
        Assert.Null(parsed.Error);
        var options = Assert.IsType<SkillCommandOptions>(parsed.Command);
        Assert.Equal("custom/skills", options.Output);
        Assert.True(options.Force);

        var positional = CommandLine.Parse(["skill", "skills/elsie"]);
        Assert.Null(positional.Error);
        var positionalOptions = Assert.IsType<SkillCommandOptions>(positional.Command);
        Assert.Equal("skills/elsie", positionalOptions.Output);
        Assert.False(positionalOptions.Force);

        var unknown = CommandLine.Parse(["skill", "--project", "x"]);
        Assert.Null(unknown.Command);
        Assert.Contains("Unknown option", unknown.Error, StringComparison.Ordinal);
    }

    [Fact]
    public void Help_mentions_skill_command()
    {
        Assert.Contains("elsie skill", HelpText.Full, StringComparison.Ordinal);
        Assert.Contains("--force", HelpText.For("skill"), StringComparison.Ordinal);
        Assert.Contains(".claude/skills/elsie", HelpText.For("skill"), StringComparison.Ordinal);
    }
}
