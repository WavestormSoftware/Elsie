using Xunit;

namespace Elsie.Cli.Tests;

public class DevTests
{
    [Fact]
    public void Output_filter_formats_urls_and_rebuilds()
    {
        var filter = new DevOutputFilter(watch: true);

        var waiting = filter.Process("dotnet watch : Waiting for changes");
        Assert.Empty(waiting.Lines);

        var listening = filter.Process("12:00:00 Listening on http://127.0.0.1:5000/");
        Assert.Equal(["  Listening on http://127.0.0.1:5000/"], listening.Lines);

        var changed = filter.Process("dotnet watch : File changed: /tmp/App/Program.cs");
        Assert.Equal(["Change detected. Rebuilding..."], changed.Lines);

        var duplicate = filter.Process("dotnet watch : Build started...");
        Assert.Empty(duplicate.Lines);

        var restarted = filter.Process("12:00:01 Listening on http://127.0.0.1:5000/");
        Assert.Equal(["  Listening on http://127.0.0.1:5000/"], restarted.Lines);

        var secondChange = filter.Process("dotnet watch : File changed: /tmp/App/Program.cs");
        Assert.Equal(["Change detected. Rebuilding..."], secondChange.Lines);
    }

    [Fact]
    public void Output_filter_detects_port_in_use_and_keeps_app_lines()
    {
        var filter = new DevOutputFilter(watch: false);

        Assert.True(filter.Process("System.Net.Sockets.SocketException (98): Address already in use").PortInUse);
        Assert.True(filter.Process("OSError: [Errno 98] EADDRINUSE").PortInUse);

        var result = filter.Process("plain app line");
        Assert.False(result.PortInUse);
        Assert.Equal(["plain app line"], result.Lines);

        var noisyWatch = filter.Process("dotnet watch : Exited with error code 143");
        Assert.Empty(noisyWatch.Lines);
    }

    [Fact]
    public async Task Dev_runs_with_watch_and_forwards_app_arguments()
    {
        var process = FakeRunningProcess.Running();
        var runner = new FakeProcessRunner(process);
        using var temp = CreateProject("dev");
        using var output = new StringWriter();
        using var error = new StringWriter();
        using var cts = new CancellationTokenSource();

        var runTask = DevCommand.RunAsync(
            new DevCommandOptions(true, null, ["--urls", "http://localhost:5001"]),
            temp.Path,
            output,
            error,
            cts.Token,
            runner,
            key => null);

        await Task.Delay(100);
        process.Complete(0);
        var exit = await runTask.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(0, exit);
        var request = Assert.Single(runner.Requests);
        Assert.Equal("dotnet", request.FileName);
        Assert.Equal(Path.Combine(temp.Path, "dev.csproj"), request.Arguments[2]);
        Assert.Contains("watch", request.Arguments);
        Assert.Contains("--no-hot-reload", request.Arguments);
        Assert.Contains("--no-launch-profile", request.Arguments);
        var separator = request.Arguments.ToList().IndexOf("--");
        Assert.True(separator > 0);
        Assert.Equal(["--urls", "http://localhost:5001"], request.Arguments.Skip(separator + 1).ToArray());
        Assert.Equal("Development", request.Environment["DOTNET_ENVIRONMENT"]);
        Assert.Equal("1", request.Environment["DOTNET_WATCH_SUPPRESS_EMOJIS"]);
        Assert.Contains("Environment: Development", output.ToString(), StringComparison.Ordinal);
        Assert.Equal(string.Empty, error.ToString());
    }

    [Fact]
    public async Task Dev_no_watch_uses_dotnet_run_and_respects_existing_environment()
    {
        var process = FakeRunningProcess.Running();
        var runner = new FakeProcessRunner(process);
        using var temp = CreateProject("dev");
        using var output = new StringWriter();
        using var error = new StringWriter();
        using var cts = new CancellationTokenSource();

        var runTask = DevCommand.RunAsync(
            new DevCommandOptions(false, null, []),
            temp.Path,
            output,
            error,
            cts.Token,
            runner,
            key => key == "ELSIE_ENVIRONMENT" ? "Staging" : null);
        await Task.Delay(100);
        process.Complete(0);
        var exit = await runTask.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(0, exit);
        var request = Assert.Single(runner.Requests);
        Assert.Equal("run", request.Arguments[0]);
        Assert.DoesNotContain("watch", request.Arguments);
        Assert.DoesNotContain("--urls", request.Arguments);
        Assert.False(request.Environment.ContainsKey("DOTNET_ENVIRONMENT"));
        Assert.Contains("Environment: Staging", output.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Dev_cancellation_kills_child_and_returns_130()
    {
        var process = FakeRunningProcess.Running();
        var runner = new FakeProcessRunner(process);
        using var temp = CreateProject("dev");
        using var output = new StringWriter();
        using var error = new StringWriter();
        using var cts = new CancellationTokenSource();

        var runTask = DevCommand.RunAsync(
            new DevCommandOptions(true, null, []),
            temp.Path,
            output,
            error,
            cts.Token,
            runner,
            key => null);
        await Task.Delay(100);
        cts.Cancel();
        var exit = await runTask.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(130, exit);
        Assert.True(process.Killed);
        Assert.Contains("Stopped.", output.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Dev_port_in_use_kills_child_and_prints_plain_error()
    {
        var process = FakeRunningProcess.Running("Unhandled exception. System.Net.Sockets.SocketException (98): Address already in use\n");
        var runner = new FakeProcessRunner(process);
        using var temp = CreateProject("dev");
        using var output = new StringWriter();
        using var error = new StringWriter();

        var exit = await DevCommand.RunAsync(
            new DevCommandOptions(true, null, ["--urls", "http://127.0.0.1:5000"]),
            temp.Path,
            output,
            error,
            CancellationToken.None,
            runner,
            key => null).WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(1, exit);
        Assert.True(process.Killed);
        Assert.Contains("port is already in use", error.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain("Address already in use", error.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Dev_nonzero_exit_is_reported()
    {
        var process = new FakeRunningProcess(stdout: "unhandled error\n", exitCode: 42);
        var runner = new FakeProcessRunner(process);
        using var temp = CreateProject("dev");
        using var output = new StringWriter();
        using var error = new StringWriter();

        var exit = await DevCommand.RunAsync(
            new DevCommandOptions(false, null, []),
            temp.Path,
            output,
            error,
            CancellationToken.None,
            runner,
            key => null).WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(42, exit);
        Assert.Contains("exited with code 42", error.ToString(), StringComparison.Ordinal);
        Assert.Contains("unhandled error", output.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Dev_missing_project_returns_clear_error()
    {
        using var temp = new TempDirectory();
        using var output = new StringWriter();
        using var error = new StringWriter();
        var runner = new FakeProcessRunner(FakeRunningProcess.Running());

        var exit = await DevCommand.RunAsync(
            new DevCommandOptions(true, null, []),
            temp.Path,
            output,
            error,
            CancellationToken.None,
            runner,
            key => null);

        Assert.Equal(1, exit);
        Assert.Contains("No .csproj file found", error.ToString(), StringComparison.Ordinal);
        Assert.Empty(runner.Requests);
    }

    [Fact]
    public void Project_locator_reports_multiple_projects_and_resolves_explicit_path()
    {
        using var temp = new TempDirectory();
        File.WriteAllText(Path.Combine(temp.Path, "A.csproj"), "<Project />");
        File.WriteAllText(Path.Combine(temp.Path, "B.csproj"), "<Project />");

        var ambiguous = ProjectLocator.Find(temp.Path, null);
        Assert.Null(ambiguous.ProjectFile);
        Assert.Contains("More than one .csproj", ambiguous.Error, StringComparison.Ordinal);

        var explicitProject = ProjectLocator.Find(temp.Path, "A.csproj");
        Assert.Equal(Path.Combine(temp.Path, "A.csproj"), explicitProject.ProjectFile);
        Assert.Null(explicitProject.Error);

        var directory = ProjectLocator.Find(Path.GetTempPath(), temp.Path);
        Assert.Null(directory.ProjectFile);
        Assert.Contains("More than one", directory.Error, StringComparison.Ordinal);
    }

    private static TempDirectory CreateProject(string name)
    {
        var temp = new TempDirectory();
        File.WriteAllText(Path.Combine(temp.Path, name + ".csproj"), "<Project Sdk=\"Microsoft.NET.Sdk\" />");
        return temp;
    }
}
