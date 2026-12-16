using System.Text.Json;
using Xunit;

namespace Elsie.Cli.Tests;

public class RoutesCommandTests
{
    [Fact]
    public async Task Routes_prints_sorted_human_table_and_relativizes_files()
    {
        using var temp = CreateProject("App");
        var stdout = """
            Build output
            __ELSIE_ROUTES_BEGIN__
            [{"method":"POST","path":"/api/todos","handler":"TodosModule","file":"/app/Program.cs"},{"method":"GET","path":"/","handler":"AppModule","file":"/app/Program.cs"}]
            __ELSIE_ROUTES_END__
            """;
        var runner = new FakeProcessRunner(new FakeRunningProcess(stdout, exitCode: 0));
        using var output = new StringWriter();
        using var error = new StringWriter();

        var exit = await RoutesCommand.RunAsync(
            new RoutesCommandOptions(Json: false, Project: null),
            temp.Path,
            output,
            error,
            CancellationToken.None,
            runner);

        Assert.Equal(0, exit);
        Assert.Equal(string.Empty, error.ToString());
        var text = output.ToString();
        Assert.Contains("Routes (2)", text, StringComparison.Ordinal);
        Assert.True(text.IndexOf("GET (1)", StringComparison.Ordinal) < text.IndexOf("POST (1)", StringComparison.Ordinal));
        Assert.Contains("AppModule", text, StringComparison.Ordinal);
        Assert.Contains("TodosModule", text, StringComparison.Ordinal);

        var request = Assert.Single(runner.Requests);
        Assert.Equal("run", request.Arguments[0]);
        Assert.Contains("--elsie-routes", request.Arguments);
        Assert.Contains("--no-launch-profile", request.Arguments);
        Assert.Equal("1", request.Environment["ELSIE_CLI_ROUTES"]);
    }

    [Fact]
    public async Task Routes_json_returns_machine_readable_sorted_rows()
    {
        using var temp = CreateProject("App");
        var stdout = """
            __ELSIE_ROUTES_BEGIN__
            [{"method":"POST","path":"/api/todos","handler":"TodosModule","file":null},{"method":"GET","path":"/","handler":"AppModule","file":"Program.cs"}]
            __ELSIE_ROUTES_END__
            """;
        var runner = new FakeProcessRunner(new FakeRunningProcess(stdout, exitCode: 0));
        using var output = new StringWriter();
        using var error = new StringWriter();

        var exit = await RoutesCommand.RunAsync(
            new RoutesCommandOptions(Json: true, Project: null),
            temp.Path,
            output,
            error,
            CancellationToken.None,
            runner);

        Assert.Equal(0, exit);
        using var document = JsonDocument.Parse(output.ToString());
        var rows = document.RootElement.EnumerateArray().ToArray();
        Assert.Equal(2, rows.Length);
        Assert.Equal("GET", rows[0].GetProperty("method").GetString());
        Assert.Equal("/", rows[0].GetProperty("path").GetString());
        Assert.Equal("POST", rows[1].GetProperty("method").GetString());
        Assert.Equal(JsonValueKind.Null, rows[1].GetProperty("file").ValueKind);
    }

    [Fact]
    public async Task Routes_nonzero_exit_reports_output_tail()
    {
        using var temp = CreateProject("App");
        var runner = new FakeProcessRunner(new FakeRunningProcess(
            stdout: "build failed\n",
            stderr: "error CS1002: ; expected\n",
            exitCode: 2));
        using var output = new StringWriter();
        using var error = new StringWriter();

        var exit = await RoutesCommand.RunAsync(
            new RoutesCommandOptions(Json: false, Project: null),
            temp.Path,
            output,
            error,
            CancellationToken.None,
            runner);

        Assert.Equal(1, exit);
        var text = error.ToString();
        Assert.Contains("could not list routes", text, StringComparison.Ordinal);
        Assert.Contains("exited with code 2", text, StringComparison.Ordinal);
        Assert.Contains("error CS1002", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Routes_missing_markers_reports_clear_error()
    {
        using var temp = CreateProject("App");
        var runner = new FakeProcessRunner(new FakeRunningProcess(stdout: "hello\n", exitCode: 0));
        using var output = new StringWriter();
        using var error = new StringWriter();

        var exit = await RoutesCommand.RunAsync(
            new RoutesCommandOptions(Json: false, Project: null),
            temp.Path,
            output,
            error,
            CancellationToken.None,
            runner);

        Assert.Equal(1, exit);
        Assert.Contains("did not return a route table", error.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Routes_port_in_use_prints_plain_error()
    {
        using var temp = CreateProject("App");
        var runner = new FakeProcessRunner(new FakeRunningProcess(
            stdout: "",
            stderr: "System.Net.Sockets.SocketException: Address already in use\n",
            exitCode: 1));
        using var output = new StringWriter();
        using var error = new StringWriter();

        var exit = await RoutesCommand.RunAsync(
            new RoutesCommandOptions(Json: false, Project: null),
            temp.Path,
            output,
            error,
            CancellationToken.None,
            runner);

        Assert.Equal(1, exit);
        Assert.Contains("port is already in use", error.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Routes_bad_json_reports_clear_error()
    {
        using var temp = CreateProject("App");
        var stdout = "__ELSIE_ROUTES_BEGIN__\nnot json\n__ELSIE_ROUTES_END__\n";
        var runner = new FakeProcessRunner(new FakeRunningProcess(stdout, exitCode: 0));
        using var output = new StringWriter();
        using var error = new StringWriter();

        var exit = await RoutesCommand.RunAsync(
            new RoutesCommandOptions(Json: false, Project: null),
            temp.Path,
            output,
            error,
            CancellationToken.None,
            runner);

        Assert.Equal(1, exit);
        Assert.Contains("could not read the route table", error.ToString(), StringComparison.Ordinal);
    }

    private static TempDirectory CreateProject(string name)
    {
        var temp = new TempDirectory();
        File.WriteAllText(Path.Combine(temp.Path, name + ".csproj"), "<Project Sdk=\"Microsoft.NET.Sdk\" />");
        return temp;
    }
}
