using System.ComponentModel;
using System.Diagnostics;
using System.Text.Json;
using System.Xml.Linq;
using Xunit;
using Xunit.Sdk;

namespace Elsie.Cli.Tests;

public class ScaffoldBuildTests
{
    [Fact]
    public async Task Scaffolded_apps_build_and_report_routes()
    {
        var root = RepoRoot.Find();
        if (root is null)
        {
            throw SkipException.ForSkip("Repository root was not found.");
        }

        if (!await IsDotnetAvailableAsync())
        {
            throw SkipException.ForSkip("The .NET SDK is not available on PATH.");
        }

        var configuration = ResolveConfiguration(root);
        if (configuration is null)
        {
            throw SkipException.ForSkip("Elsie build artifacts are not available.");
        }

        using var temp = new TempDirectory();
        var feed = Path.Combine(temp.Path, "feed");
        var packages = Path.Combine(temp.Path, "packages");
        Directory.CreateDirectory(feed);
        Directory.CreateDirectory(packages);

        foreach (var project in new[]
        {
            "src/Elsie.Core/Elsie.Core.csproj",
            "src/Elsie/Elsie.csproj",
            "src/Elsie.Auth/Elsie.Auth.csproj"
        })
        {
            var pack = await RunProcessAsync(
                "dotnet",
                ["pack", Path.Combine(root, project), "-c", configuration, "--no-build", "--no-restore", "-o", feed],
                root,
                timeout: TimeSpan.FromSeconds(120));
            Assert.True(pack.ExitCode == 0, $"Pack failed for {project}:\n{pack.StandardOutput}\n{pack.StandardError}");
        }

        var appsRoot = Path.Combine(temp.Path, "apps");
        Directory.CreateDirectory(appsRoot);
        var cases = new[]
        {
            (Template: "elsie", Name: "HelloApp", ExpectedPaths: new[] { "/", "/hello/{name}" }),
            (Template: "elsie-api", Name: "TodosApi", ExpectedPaths: new[] { "/csrf", "/login", "/api/todos" })
        };

        foreach (var (template, name, expectedPaths) in cases)
        {
            using var output = new StringWriter();
            using var error = new StringWriter();
            var scaffoldExit = NewCommand.Run(
                new NewCommandOptions(name, template, null, Force: false),
                appsRoot,
                output,
                error);
            Assert.Equal(0, scaffoldExit);
            Assert.Equal(string.Empty, error.ToString());

            var appDirectory = Path.Combine(appsRoot, name);
            WriteNuGetConfig(appDirectory, feed);

            var build = await RunProcessAsync(
                "dotnet",
                ["build"],
                appDirectory,
                timeout: TimeSpan.FromSeconds(120),
                new Dictionary<string, string?>
                {
                    ["NUGET_PACKAGES"] = packages,
                    ["DOTNET_NOLOGO"] = "1",
                    ["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1"
                });
            Assert.True(
                build.ExitCode == 0,
                $"Build failed for the '{template}' template:\n{build.StandardOutput}\n{build.StandardError}");

            var run = await RunProcessAsync(
                "dotnet",
                ["run", "--no-build", "--no-launch-profile", "--", "--elsie-routes"],
                appDirectory,
                timeout: TimeSpan.FromSeconds(30),
                new Dictionary<string, string?>
                {
                    ["DOTNET_ENVIRONMENT"] = "Development",
                    ["DOTNET_NOLOGO"] = "1",
                    ["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1"
                });
            Assert.True(
                run.ExitCode == 0,
                $"Route listing failed for the '{template}' template:\n{run.StandardOutput}\n{run.StandardError}");

            var json = ExtractRoutePayload(run.StandardOutput);
            using var document = JsonDocument.Parse(json);
            var routes = document.RootElement.EnumerateArray()
                .Select(static r => new
                {
                    Method = r.GetProperty("method").GetString() ?? string.Empty,
                    Path = r.GetProperty("path").GetString() ?? string.Empty,
                    Handler = r.GetProperty("handler").GetString() ?? string.Empty,
                    File = r.GetProperty("file").GetString()
                })
                .ToArray();

            foreach (var expectedPath in expectedPaths)
            {
                var matching = routes.Where(r => r.Path == expectedPath).ToArray();
                Assert.NotEmpty(matching);
                foreach (var route in matching)
                {
                    Assert.False(string.IsNullOrWhiteSpace(route.Method));
                    Assert.False(string.IsNullOrWhiteSpace(route.Handler));
                    Assert.NotNull(route.File);
                    Assert.EndsWith("Program.cs", route.File, StringComparison.Ordinal);
                }
            }
        }
    }

    private static string? ResolveConfiguration(string root)
    {
        foreach (var configuration in new[] { "Release", "Debug" })
        {
            if (File.Exists(Path.Combine(root, "src", "Elsie", "bin", configuration, "net10.0", "Elsie.Web.dll")))
            {
                return configuration;
            }
        }

        return null;
    }

    private static void WriteNuGetConfig(string directory, string feed)
    {
        var document = new XDocument(
            new XElement(
                "configuration",
                new XElement(
                    "packageSources",
                    new XElement("clear"),
                    new XElement(
                        "add",
                        new XAttribute("key", "local"),
                        new XAttribute("value", feed)),
                    new XElement(
                        "add",
                        new XAttribute("key", "nuget"),
                        new XAttribute("value", "https://api.nuget.org/v3/index.json")))));
        document.Save(Path.Combine(directory, "NuGet.config"));
    }

    private static string ExtractRoutePayload(string stdout)
    {
        var lines = stdout.Split('\n').Select(static l => l.Trim()).ToArray();
        var begin = Array.IndexOf(lines, "__ELSIE_ROUTES_BEGIN__");
        var end = Array.IndexOf(lines, "__ELSIE_ROUTES_END__");
        Assert.True(begin >= 0 && end > begin, $"Route payload markers were not found in:\n{stdout}");
        return string.Join('\n', lines[(begin + 1)..end]);
    }

    private static async Task<bool> IsDotnetAvailableAsync()
    {
        try
        {
            var result = await RunProcessAsync(
                "dotnet",
                ["--version"],
                Directory.GetCurrentDirectory(),
                timeout: TimeSpan.FromSeconds(15)).ConfigureAwait(false);
            return result.ExitCode == 0;
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            return false;
        }
    }

    private static async Task<ProcessOutput> RunProcessAsync(
        string fileName,
        IReadOnlyList<string> arguments,
        string workingDirectory,
        TimeSpan timeout,
        IReadOnlyDictionary<string, string?>? environment = null)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = fileName,
            WorkingDirectory = workingDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        foreach (var argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        // Never let a persistent MSBuild/VBCS node inherit the child's stdout/stderr pipes:
        // those nodes outlive `dotnet build` and would keep ReadToEndAsync waiting until timeout.
        startInfo.Environment["MSBUILDDISABLENODEREUSE"] = "1";
        startInfo.Environment["DOTNET_CLI_DO_NOT_USE_MSBUILD_SERVER"] = "1";
        startInfo.Environment["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1";

        if (environment is not null)
        {
            foreach (var (key, value) in environment)
            {
                if (value is null)
                {
                    startInfo.Environment.Remove(key);
                }
                else
                {
                    startInfo.Environment[key] = value;
                }
            }
        }

        using var process = Process.Start(startInfo)
            ?? throw new InvalidOperationException($"Could not start '{fileName}'.");
        var stdoutTask = process.StandardOutput.ReadToEndAsync();
        var stderrTask = process.StandardError.ReadToEndAsync();
        using var cts = new CancellationTokenSource(timeout);
        try
        {
            await process.WaitForExitAsync(cts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            try
            {
                if (!process.HasExited)
                {
                    process.Kill(entireProcessTree: true);
                }
            }
            catch (Exception ex) when (ex is InvalidOperationException or NotSupportedException or Win32Exception)
            {
            }

            var partialOut = await stdoutTask.ConfigureAwait(false);
            var partialErr = await stderrTask.ConfigureAwait(false);
            return new ProcessOutput(-1, partialOut, partialErr + "\nTimed out.");
        }

        var stdout = await stdoutTask.ConfigureAwait(false);
        var stderr = await stderrTask.ConfigureAwait(false);
        return new ProcessOutput(process.ExitCode, stdout, stderr);
    }

    private sealed record ProcessOutput(int ExitCode, string StandardOutput, string StandardError);
}
