using System.Reflection;

namespace Elsie.Cli;

internal static class CliApplication
{
    public static async Task<int> RunAsync(
        string[] args,
        TextWriter? output = null,
        TextWriter? error = null,
        CancellationToken cancellationToken = default,
        IProcessRunner? processRunner = null,
        string? workingDirectory = null,
        Func<string, string?>? environmentLookup = null)
    {
        output ??= Console.Out;
        error ??= Console.Error;
        var cwd = workingDirectory ?? Directory.GetCurrentDirectory();
        var runner = processRunner ?? new SystemProcessRunner();

        var parsed = CommandLine.Parse(args);
        if (parsed.Error is not null)
        {
            error.WriteLine($"Error: {parsed.Error}");
            return 1;
        }

        switch (parsed.Command)
        {
            case HelpCommand help:
                output.WriteLine(HelpText.For(help.Topic));
                return 0;
            case VersionCommand:
                output.WriteLine(GetVersion());
                return 0;
            case NewCommandOptions newOptions:
                return NewCommand.Run(newOptions, cwd, output, error);
            case DevCommandOptions devOptions:
                return await DevCommand.RunAsync(
                    devOptions,
                    cwd,
                    output,
                    error,
                    cancellationToken,
                    runner,
                    environmentLookup).ConfigureAwait(false);
            case RoutesCommandOptions routesOptions:
                return await RoutesCommand.RunAsync(
                    routesOptions,
                    cwd,
                    output,
                    error,
                    cancellationToken,
                    runner).ConfigureAwait(false);
            case SkillCommandOptions skillOptions:
                return SkillCommand.Run(skillOptions, cwd, output, error);
            default:
                error.WriteLine("Error: unsupported command.");
                return 1;
        }
    }

    internal static string GetVersion()
    {
        var informational = typeof(CliApplication).Assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        if (!string.IsNullOrWhiteSpace(informational))
        {
            var plus = informational.IndexOf('+', StringComparison.Ordinal);
            return plus > 0 ? informational[..plus] : informational;
        }

        return typeof(CliApplication).Assembly.GetName().Version?.ToString() ?? "0.0.0";
    }

    public static async Task<int> RunConsoleAsync(string[] args)
    {
        using var cts = new CancellationTokenSource();
        ConsoleCancelEventHandler handler = (_, e) =>
        {
            e.Cancel = true;
            cts.Cancel();
        };
        Console.CancelKeyPress += handler;
        try
        {
            return await RunAsync(args, Console.Out, Console.Error, cts.Token).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            Console.Error.WriteLine($"Error: {ex.Message}");
            return 1;
        }
        finally
        {
            Console.CancelKeyPress -= handler;
        }
    }
}
