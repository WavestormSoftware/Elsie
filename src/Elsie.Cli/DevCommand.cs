using System.Globalization;

namespace Elsie.Cli;

internal static class DevCommand
{
    public static async Task<int> RunAsync(
        DevCommandOptions options,
        string workingDirectory,
        TextWriter output,
        TextWriter error,
        CancellationToken cancellationToken,
        IProcessRunner runner,
        Func<string, string?>? environmentLookup = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(error);
        ArgumentNullException.ThrowIfNull(runner);

        var lookup = environmentLookup ?? Environment.GetEnvironmentVariable;
        var lookupResult = ProjectLocator.Find(workingDirectory, options.Project);
        if (lookupResult.ProjectFile is null)
        {
            error.WriteLine($"Error: {lookupResult.Error}");
            return 1;
        }

        var projectFile = lookupResult.ProjectFile;
        var projectDirectory = Path.GetDirectoryName(projectFile) ?? workingDirectory;
        var environmentName = lookup("DOTNET_ENVIRONMENT");
        if (string.IsNullOrWhiteSpace(environmentName))
        {
            environmentName = lookup("ELSIE_ENVIRONMENT");
        }

        var environmentOverridden = string.IsNullOrWhiteSpace(environmentName);
        if (environmentOverridden)
        {
            environmentName = "Development";
        }

        var environment = new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            ["DOTNET_NOLOGO"] = "1",
            ["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1"
        };
        if (environmentOverridden)
        {
            environment["DOTNET_ENVIRONMENT"] = "Development";
        }

        if (options.Watch)
        {
            environment["DOTNET_WATCH_SUPPRESS_EMOJIS"] = "1";
        }

        var arguments = new List<string>();
        if (options.Watch)
        {
            arguments.AddRange(["watch", "--project", projectFile, "--no-launch-profile", "--no-hot-reload", "run"]);
        }
        else
        {
            arguments.AddRange(["run", "--project", projectFile, "--no-launch-profile"]);
        }

        if (options.AppArguments.Count > 0)
        {
            arguments.Add("--");
            arguments.AddRange(options.AppArguments);
        }

        output.WriteLine($"Elsie dev: {Path.GetFileNameWithoutExtension(projectFile)}");
        output.WriteLine($"Project: {projectFile}");
        output.WriteLine($"Environment: {environmentName}");
        output.WriteLine(options.Watch
            ? "Watch: on (save a file to rebuild; press Ctrl+C to stop)"
            : "Watch: off (press Ctrl+C to stop)");
        if (options.AppArguments.Count > 0)
        {
            output.WriteLine($"App arguments: {string.Join(' ', options.AppArguments)}");
        }

        output.WriteLine();

        IRunningProcess process;
        try
        {
            process = runner.Start(new ProcessRequest("dotnet", arguments, projectDirectory, environment));
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            error.WriteLine($"Error: could not start 'dotnet': {ex.Message}");
            return 1;
        }

        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var portInUse = 0;
        var writeLock = new object();
        var stdoutFilter = new DevOutputFilter(options.Watch);
        var stderrFilter = new DevOutputFilter(options.Watch);

        using var _ = process;
        var pumps = new[]
        {
            PumpAsync(process.StandardOutput, stdoutFilter),
            PumpAsync(process.StandardError, stderrFilter)
        };

        async Task PumpAsync(TextReader reader, DevOutputFilter filter)
        {
            while (true)
            {
                string? line;
                try
                {
                    line = await reader.ReadLineAsync().ConfigureAwait(false);
                }
                catch (ObjectDisposedException)
                {
                    break;
                }

                if (line is null)
                {
                    break;
                }

                if (Volatile.Read(ref portInUse) != 0)
                {
                    continue;
                }

                var result = filter.Process(line);
                if (result.PortInUse)
                {
                    Interlocked.Exchange(ref portInUse, 1);
                    linked.Cancel();
                    continue;
                }

                if (result.Lines.Count == 0)
                {
                    continue;
                }

                lock (writeLock)
                {
                    foreach (var text in result.Lines)
                    {
                        output.WriteLine(text);
                    }
                }
            }
        }

        var exitCode = 0;
        var canceled = false;
        try
        {
            exitCode = await process.WaitForExitAsync(linked.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            canceled = true;
        }
        finally
        {
            if (!process.HasExited)
            {
                process.KillTree();
            }
        }

        await WaitForPumpsAsync(pumps).ConfigureAwait(false);

        if (Volatile.Read(ref portInUse) != 0)
        {
            error.WriteLine(ErrorMessages.PortInUse(options.Watch));
            return 1;
        }

        if (canceled)
        {
            output.WriteLine("Stopped.");
            return 130;
        }

        if (exitCode != 0)
        {
            error.WriteLine(string.Create(
                CultureInfo.InvariantCulture,
                $"Error: the app exited with code {exitCode}."));
            return exitCode > 0 ? exitCode : 1;
        }

        return 0;
    }

    private static async Task WaitForPumpsAsync(Task[] pumps)
    {
        try
        {
            await Task.WhenAll(pumps).WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is TimeoutException or OperationCanceledException or ObjectDisposedException)
        {
        }
    }
}
