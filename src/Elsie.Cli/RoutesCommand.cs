using System.Globalization;
using System.Text.Json;

namespace Elsie.Cli;

internal static class RoutesCommand
{
    private const string BeginMarker = "__ELSIE_ROUTES_BEGIN__";
    private const string EndMarker = "__ELSIE_ROUTES_END__";
    private static readonly TimeSpan s_timeout = TimeSpan.FromSeconds(120);

    private static readonly JsonSerializerOptions s_routeJsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    public static async Task<int> RunAsync(
        RoutesCommandOptions options,
        string workingDirectory,
        TextWriter output,
        TextWriter error,
        CancellationToken cancellationToken,
        IProcessRunner runner)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(error);
        ArgumentNullException.ThrowIfNull(runner);

        var lookup = ProjectLocator.Find(workingDirectory, options.Project);
        if (lookup.ProjectFile is null)
        {
            error.WriteLine($"Error: {lookup.Error}");
            return 1;
        }

        var projectFile = lookup.ProjectFile;
        var projectDirectory = Path.GetDirectoryName(projectFile) ?? workingDirectory;
        var arguments = new List<string>
        {
            "run",
            "--project",
            projectFile,
            "--no-launch-profile",
            "--",
            "--elsie-routes"
        };
        var environment = new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            ["DOTNET_NOLOGO"] = "1",
            ["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1",
            ["ELSIE_CLI_ROUTES"] = "1"
        };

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

        using var processScope = process;
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(s_timeout);

        var sync = new object();
        var allLines = new List<string>();
        var payloadLines = new List<string>();
        var capturing = false;
        var sawBegin = false;
        var portInUse = false;

        async Task ReadStreamAsync(TextReader reader, bool isStdout)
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

                lock (sync)
                {
                    allLines.Add(line);
                    if (DevOutputFilter.MentionsPortInUse(line))
                    {
                        portInUse = true;
                    }

                    if (isStdout)
                    {
                        var trimmed = line.Trim();
                        if (trimmed == BeginMarker)
                        {
                            capturing = true;
                            sawBegin = true;
                        }
                        else if (trimmed == EndMarker)
                        {
                            capturing = false;
                        }
                        else if (capturing)
                        {
                            payloadLines.Add(line);
                        }
                    }
                }
            }
        }

        var pumps = new[]
        {
            ReadStreamAsync(process.StandardOutput, isStdout: true),
            ReadStreamAsync(process.StandardError, isStdout: false)
        };

        var exitCode = 0;
        var timedOut = false;
        var canceled = false;
        try
        {
            exitCode = await process.WaitForExitAsync(timeoutCts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                canceled = true;
            }
            else
            {
                timedOut = true;
            }
        }
        finally
        {
            if (!process.HasExited)
            {
                process.KillTree();
            }
        }

        try
        {
            await Task.WhenAll(pumps).WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is TimeoutException or OperationCanceledException or ObjectDisposedException)
        {
        }

        if (canceled)
        {
            return 130;
        }

        if (portInUse)
        {
            error.WriteLine(ErrorMessages.PortInUse());
            return 1;
        }

        if (timedOut)
        {
            error.WriteLine("Error: timed out while starting the app to list routes.");
            return 1;
        }

        if (exitCode != 0)
        {
            error.WriteLine(string.Create(
                CultureInfo.InvariantCulture,
                $"Error: could not list routes (the app exited with code {exitCode})."));
            WriteOutputTail(error, allLines);
            return 1;
        }

        if (!sawBegin)
        {
            error.WriteLine("Error: the app did not return a route table. Make sure Program.cs calls ElsieApp.Run or ElsieWeb.Run.");
            WriteOutputTail(error, allLines);
            return 1;
        }

        List<RouteEntry>? entries;
        try
        {
            entries = JsonSerializer.Deserialize<List<RouteEntry>>(
                string.Join('\n', payloadLines),
                s_routeJsonOptions);
        }
        catch (JsonException ex)
        {
            error.WriteLine($"Error: could not read the route table returned by the app: {ex.Message}");
            return 1;
        }

        if (entries is null)
        {
            entries = [];
        }

        var normalized = entries.Select(entry => NormalizeFile(entry, projectDirectory)).ToArray();
        output.WriteLine(options.Json
            ? RouteTableFormatter.FormatJson(normalized)
            : RouteTableFormatter.FormatHuman(normalized));
        return 0;
    }

    private static RouteEntry NormalizeFile(RouteEntry entry, string projectDirectory)
    {
        if (string.IsNullOrWhiteSpace(entry.File))
        {
            return entry with { File = null };
        }

        var file = entry.File;
        if (Path.IsPathRooted(file))
        {
            var relative = Path.GetRelativePath(projectDirectory, file);
            if (!relative.StartsWith("..", StringComparison.Ordinal) && relative != ".")
            {
                file = relative;
            }
        }

        return entry with { File = file.Replace('\\', '/') };
    }

    private static void WriteOutputTail(TextWriter error, IReadOnlyList<string> lines)
    {
        var tail = lines
            .Where(static l => !string.IsNullOrWhiteSpace(l))
            .TakeLast(15)
            .ToArray();
        if (tail.Length == 0)
        {
            return;
        }

        error.WriteLine("Output:");
        foreach (var line in tail)
        {
            error.WriteLine($"  {line}");
        }
    }
}
