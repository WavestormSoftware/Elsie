using Xunit;

namespace Elsie.Cli.Tests;

public class CommandLineTests
{
    [Fact]
    public void New_defaults_to_elsie_template_and_no_output_override()
    {
        var parsed = CommandLine.Parse(["new", "HelloApp"]);

        Assert.Null(parsed.Error);
        var options = Assert.IsType<NewCommandOptions>(parsed.Command);
        Assert.Equal("HelloApp", options.Name);
        Assert.Equal("elsie", options.Template);
        Assert.Null(options.Output);
        Assert.False(options.Force);
    }

    [Fact]
    public void New_parses_template_output_and_force_options()
    {
        var parsed = CommandLine.Parse(
            ["new", "HelloApp", "-t", "elsie-api", "-o", "src/HelloApp", "--force"]);

        Assert.Null(parsed.Error);
        var options = Assert.IsType<NewCommandOptions>(parsed.Command);
        Assert.Equal("HelloApp", options.Name);
        Assert.Equal("elsie-api", options.Template);
        Assert.Equal("src/HelloApp", options.Output);
        Assert.True(options.Force);
    }

    [Theory]
    [InlineData("--api")]
    [InlineData("-t")]
    public void New_selects_api_template_with_alias(string option)
    {
        var args = option == "--api"
            ? new[] { "new", "TodosApi", "--api" }
            : new[] { "new", "TodosApi", "-t", "elsie-api" };

        var parsed = CommandLine.Parse(args);

        Assert.Null(parsed.Error);
        var options = Assert.IsType<NewCommandOptions>(parsed.Command);
        Assert.Equal("elsie-api", options.Template);
    }

    [Fact]
    public void New_accepts_equals_option_forms()
    {
        var parsed = CommandLine.Parse(
            ["new", "App", "--template=elsie-api", "--output=folder"]);

        Assert.Null(parsed.Error);
        var options = Assert.IsType<NewCommandOptions>(parsed.Command);
        Assert.Equal("elsie-api", options.Template);
        Assert.Equal("folder", options.Output);
    }

    [Fact]
    public void New_requires_a_name()
    {
        var parsed = CommandLine.Parse(["new"]);

        Assert.Null(parsed.Command);
        Assert.Contains("Missing app name", parsed.Error, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("1app")]
    [InlineData("my-app")]
    [InlineData("../evil")]
    [InlineData("hello world")]
    public void New_rejects_invalid_names(string name)
    {
        var parsed = CommandLine.Parse(["new", name]);

        Assert.Null(parsed.Command);
        Assert.Contains("Invalid app name", parsed.Error, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("App")]
    [InlineData("_app1")]
    [InlineData("HelloApp")]
    public void NameValidator_accepts_identifier_names(string name)
    {
        Assert.Null(NameValidator.Validate(name));
    }

    [Fact]
    public void New_rejects_unknown_template()
    {
        var parsed = CommandLine.Parse(["new", "App", "-t", "web"]);

        Assert.Null(parsed.Command);
        Assert.Contains("Unknown template", parsed.Error, StringComparison.Ordinal);
    }

    [Fact]
    public void New_rejects_missing_option_value()
    {
        var parsed = CommandLine.Parse(["new", "App", "--output"]);

        Assert.Null(parsed.Command);
        Assert.Contains("needs a value", parsed.Error, StringComparison.Ordinal);
    }

    [Fact]
    public void New_rejects_unknown_option_and_extra_argument()
    {
        var unknown = CommandLine.Parse(["new", "App", "--wat"]);
        Assert.Contains("Unknown option", unknown.Error, StringComparison.Ordinal);

        var extra = CommandLine.Parse(["new", "App", "Extra"]);
        Assert.Contains("Unexpected argument", extra.Error, StringComparison.Ordinal);
    }

    [Fact]
    public void Dev_defaults_to_watch_and_no_app_arguments()
    {
        var parsed = CommandLine.Parse(["dev"]);

        Assert.Null(parsed.Error);
        var options = Assert.IsType<DevCommandOptions>(parsed.Command);
        Assert.True(options.Watch);
        Assert.Null(options.Project);
        Assert.Empty(options.AppArguments);
    }

    [Fact]
    public void Dev_passes_arguments_after_separator_to_the_app()
    {
        var parsed = CommandLine.Parse(["dev", "--no-watch", "--", "--urls", "http://localhost:5001"]);

        Assert.Null(parsed.Error);
        var options = Assert.IsType<DevCommandOptions>(parsed.Command);
        Assert.False(options.Watch);
        Assert.Equal(["--urls", "http://localhost:5001"], options.AppArguments);
    }

    [Fact]
    public void Dev_parses_project_option()
    {
        var parsed = CommandLine.Parse(["dev", "-p", "src/App/App.csproj"]);

        Assert.Null(parsed.Error);
        var options = Assert.IsType<DevCommandOptions>(parsed.Command);
        Assert.Equal("src/App/App.csproj", options.Project);
    }

    [Fact]
    public void Dev_rejects_positional_arguments_before_separator()
    {
        var parsed = CommandLine.Parse(["dev", "run"]);

        Assert.Null(parsed.Command);
        Assert.Contains("after '--'", parsed.Error, StringComparison.Ordinal);
    }

    [Fact]
    public void Dev_rejects_unknown_option_before_separator()
    {
        var parsed = CommandLine.Parse(["dev", "--urls", "http://localhost:5001"]);

        Assert.Null(parsed.Command);
        Assert.Contains("Unknown option '--urls'", parsed.Error, StringComparison.Ordinal);
    }

    [Fact]
    public void Routes_parses_json_and_project_options()
    {
        var parsed = CommandLine.Parse(["routes", "--json", "-p", "src/App"]);

        Assert.Null(parsed.Error);
        var options = Assert.IsType<RoutesCommandOptions>(parsed.Command);
        Assert.True(options.Json);
        Assert.Equal("src/App", options.Project);
    }

    [Fact]
    public void Routes_rejects_unknown_option()
    {
        var parsed = CommandLine.Parse(["routes", "--format"]);

        Assert.Null(parsed.Command);
        Assert.Contains("Unknown option", parsed.Error, StringComparison.Ordinal);
    }

    [Fact]
    public void Help_and_version_commands_parse()
    {
        Assert.IsType<HelpCommand>(CommandLine.Parse([]).Command);
        Assert.IsType<HelpCommand>(CommandLine.Parse(["--help"]).Command);
        var topic = Assert.IsType<HelpCommand>(CommandLine.Parse(["help", "dev"]).Command);
        Assert.Equal("dev", topic.Topic);
        Assert.IsType<VersionCommand>(CommandLine.Parse(["--version"]).Command);
        Assert.IsType<VersionCommand>(CommandLine.Parse(["-v"]).Command);
    }

    [Fact]
    public void Unknown_command_returns_clear_error()
    {
        var parsed = CommandLine.Parse(["opne"]);

        Assert.Null(parsed.Command);
        Assert.Contains("Unknown command 'opne'", parsed.Error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Application_prints_help_and_version_and_returns_nonzero_on_error()
    {
        using var output = new StringWriter();
        using var error = new StringWriter();

        var helpExit = await CliApplication.RunAsync(["help"], output, error);
        Assert.Equal(0, helpExit);
        Assert.Contains("elsie new <name>", output.ToString(), StringComparison.Ordinal);

        using var versionOutput = new StringWriter();
        var versionExit = await CliApplication.RunAsync(["--version"], versionOutput, error);
        Assert.Equal(0, versionExit);
        Assert.False(string.IsNullOrWhiteSpace(versionOutput.ToString()));

        using var errorOutput = new StringWriter();
        var badExit = await CliApplication.RunAsync(["nope"], output, errorOutput);
        Assert.Equal(1, badExit);
        Assert.Contains("Unknown command", errorOutput.ToString(), StringComparison.Ordinal);
    }
}
