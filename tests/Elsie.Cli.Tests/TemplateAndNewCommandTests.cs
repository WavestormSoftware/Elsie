using Xunit;

namespace Elsie.Cli.Tests;

public class TemplateAndNewCommandTests
{
    [Fact]
    public void Catalog_contains_both_templates()
    {
        Assert.Equal(["elsie", "elsie-api"], TemplateCatalog.Names);

        var minimal = TemplateCatalog.Get("elsie");
        Assert.Equal(["ElsieApp.csproj", "Program.cs"], minimal.Files.Select(f => f.RelativePath).ToArray());
        Assert.Equal("ElsieApp.csproj", minimal.ProjectFile);

        var api = TemplateCatalog.Get("elsie-api");
        Assert.Equal(["ElsieApi.csproj", "Program.cs"], api.Files.Select(f => f.RelativePath).ToArray());
        Assert.Equal("ElsieApi.csproj", api.ProjectFile);
    }

    [Fact]
    public void Embedded_templates_match_repository_template_files()
    {
        var root = RepoRoot.Find();
        if (root is null)
        {
            return;
        }

        foreach (var template in TemplateCatalog.Names)
        {
            foreach (var file in TemplateCatalog.Get(template).Files)
            {
                var diskPath = Path.Combine(root, "templates", template, file.RelativePath);
                Assert.True(File.Exists(diskPath), $"Missing template file {diskPath}");
                Assert.Equal(File.ReadAllBytes(diskPath), file.Content);
            }
        }
    }

    [Fact]
    public void New_scaffolds_minimal_template_with_expected_tree_and_next_commands()
    {
        using var temp = new TempDirectory();
        using var output = new StringWriter();
        using var error = new StringWriter();

        var exit = NewCommand.Run(
            new NewCommandOptions("HelloApp", "elsie", null, Force: false),
            temp.Path,
            output,
            error);

        Assert.Equal(0, exit);
        Assert.Equal(string.Empty, error.ToString());
        var appDir = Path.Combine(temp.Path, "HelloApp");
        Assert.Equal(["HelloApp.csproj", "Program.cs"], Directory.GetFiles(appDir).Select(static p => Path.GetFileName(p) ?? p).Order().ToArray());

        var csproj = File.ReadAllText(Path.Combine(appDir, "HelloApp.csproj"));
        Assert.Contains("<PackageReference Include=\"Elsie\" Version=\"", csproj, StringComparison.Ordinal);
        Assert.DoesNotContain("Elsie.Auth", csproj, StringComparison.Ordinal);
        Assert.Equal(
            TemplateCatalog.ReadText(TemplateCatalog.Get("elsie").Files.Single(f => f.RelativePath == "Program.cs")),
            File.ReadAllText(Path.Combine(appDir, "Program.cs")));

        var text = output.ToString();
        Assert.Contains("Created HelloApp", text, StringComparison.Ordinal);
        Assert.Contains("cd HelloApp", text, StringComparison.Ordinal);
        Assert.Contains("dotnet restore", text, StringComparison.Ordinal);
        Assert.Contains("dotnet run", text, StringComparison.Ordinal);
        Assert.Contains("elsie dev", text, StringComparison.Ordinal);
        Assert.Contains("http://127.0.0.1:5000/", text, StringComparison.Ordinal);
    }

    [Fact]
    public void New_scaffolds_api_template_with_auth_reference()
    {
        using var temp = new TempDirectory();
        using var output = new StringWriter();
        using var error = new StringWriter();

        var exit = NewCommand.Run(
            new NewCommandOptions("TodosApi", "elsie-api", "custom", Force: false),
            temp.Path,
            output,
            error);

        Assert.Equal(0, exit);
        var appDir = Path.Combine(temp.Path, "custom");
        Assert.Equal(["Program.cs", "TodosApi.csproj"], Directory.GetFiles(appDir).Select(static p => Path.GetFileName(p) ?? p).Order().ToArray());
        var csproj = File.ReadAllText(Path.Combine(appDir, "TodosApi.csproj"));
        Assert.Contains("<PackageReference Include=\"Elsie\" Version=\"", csproj, StringComparison.Ordinal);
        Assert.Contains("<PackageReference Include=\"Elsie.Auth\" Version=\"", csproj, StringComparison.Ordinal);
        var expectedProgram = TemplateCatalog.ReadText(
            TemplateCatalog.Get("elsie-api").Files.Single(f => f.RelativePath == "Program.cs"));
        Assert.Equal(expectedProgram, File.ReadAllText(Path.Combine(appDir, "Program.cs")));
        Assert.Contains("cd custom", output.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void New_refuses_non_empty_folder_without_force()
    {
        using var temp = new TempDirectory();
        var appDir = Path.Combine(temp.Path, "App");
        Directory.CreateDirectory(appDir);
        File.WriteAllText(Path.Combine(appDir, "keep.txt"), "keep");
        using var output = new StringWriter();
        using var error = new StringWriter();

        var exit = NewCommand.Run(
            new NewCommandOptions("App", "elsie", null, Force: false),
            temp.Path,
            output,
            error);

        Assert.Equal(1, exit);
        Assert.Contains("not empty", error.ToString(), StringComparison.Ordinal);
        Assert.Contains("--force", error.ToString(), StringComparison.Ordinal);
        Assert.False(File.Exists(Path.Combine(appDir, "App.csproj")));
        Assert.False(File.Exists(Path.Combine(appDir, "Program.cs")));
        Assert.Equal("keep", File.ReadAllText(Path.Combine(appDir, "keep.txt")));
    }

    [Fact]
    public void New_with_force_overwrites_template_files_and_keeps_other_files()
    {
        using var temp = new TempDirectory();
        var appDir = Path.Combine(temp.Path, "App");
        Directory.CreateDirectory(appDir);
        File.WriteAllText(Path.Combine(appDir, "keep.txt"), "keep");
        File.WriteAllText(Path.Combine(appDir, "Program.cs"), "old");
        using var output = new StringWriter();
        using var error = new StringWriter();

        var exit = NewCommand.Run(
            new NewCommandOptions("App", "elsie", null, Force: true),
            temp.Path,
            output,
            error);

        Assert.Equal(0, exit);
        Assert.Equal("keep", File.ReadAllText(Path.Combine(appDir, "keep.txt")));
        Assert.NotEqual("old", File.ReadAllText(Path.Combine(appDir, "Program.cs")));
        Assert.True(File.Exists(Path.Combine(appDir, "App.csproj")));
    }

    [Fact]
    public void New_accepts_empty_existing_folder()
    {
        using var temp = new TempDirectory();
        var appDir = Path.Combine(temp.Path, "App");
        Directory.CreateDirectory(appDir);
        using var output = new StringWriter();
        using var error = new StringWriter();

        var exit = NewCommand.Run(
            new NewCommandOptions("App", "elsie", null, Force: false),
            temp.Path,
            output,
            error);

        Assert.Equal(0, exit);
        Assert.True(File.Exists(Path.Combine(appDir, "App.csproj")));
    }

    [Fact]
    public void New_rejects_output_path_that_is_a_file()
    {
        using var temp = new TempDirectory();
        File.WriteAllText(Path.Combine(temp.Path, "taken"), "x");
        using var output = new StringWriter();
        using var error = new StringWriter();

        var exit = NewCommand.Run(
            new NewCommandOptions("App", "elsie", "taken", Force: true),
            temp.Path,
            output,
            error);

        Assert.Equal(1, exit);
        Assert.Contains("is a file", error.ToString(), StringComparison.Ordinal);
    }
}
