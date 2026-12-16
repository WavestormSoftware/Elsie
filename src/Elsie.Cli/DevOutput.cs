using System.Text.RegularExpressions;

namespace Elsie.Cli;

internal sealed record DevOutputResult(IReadOnlyList<string> Lines, bool PortInUse);

internal sealed partial class DevOutputFilter
{
    private static readonly string[] s_portInUseMarkers =
    [
        "address already in use",
        "only one usage of each socket address",
        "eaddrinuse",
        "failed to bind to address"
    ];

    private readonly bool _watch;
    private bool _rebuilding;

    public DevOutputFilter(bool watch)
    {
        _watch = watch;
    }

    public static bool MentionsPortInUse(string line)
    {
        var lowered = line.ToLowerInvariant();
        foreach (var marker in s_portInUseMarkers)
        {
            if (lowered.Contains(marker, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    public DevOutputResult Process(string rawLine)
    {
        var line = EraseAnsi(rawLine).TrimEnd('\r');
        var trimmed = line.Trim();
        if (trimmed.Length == 0)
        {
            return new DevOutputResult([], false);
        }

        if (MentionsPortInUse(trimmed))
        {
            return new DevOutputResult([], true);
        }

        if (trimmed.StartsWith("dotnet watch", StringComparison.OrdinalIgnoreCase))
        {
            return ProcessWatchLine(trimmed);
        }

        var listening = ExtractListeningUrl(trimmed);
        if (listening is not null)
        {
            _rebuilding = false;
            return new DevOutputResult([$"  Listening on {listening}"], false);
        }

        return new DevOutputResult([line], false);
    }

    private DevOutputResult ProcessWatchLine(string trimmed)
    {
        var message = trimmed;
        var colon = trimmed.IndexOf(':');
        if (colon >= 0)
        {
            message = trimmed[(colon + 1)..].Trim();
        }

        if (message.Length == 0)
        {
            return new DevOutputResult([], false);
        }

        if (message.Contains("Waiting for changes", StringComparison.OrdinalIgnoreCase))
        {
            _rebuilding = false;
            return new DevOutputResult([], false);
        }

        if (message.StartsWith("File changed", StringComparison.OrdinalIgnoreCase)
            || message.Contains("Build started", StringComparison.OrdinalIgnoreCase)
            || message.Contains("Building", StringComparison.OrdinalIgnoreCase)
            || message.Contains("Restarting", StringComparison.OrdinalIgnoreCase)
            || message.Contains("Applying changes", StringComparison.OrdinalIgnoreCase))
        {
            if (!_watch || _rebuilding)
            {
                return new DevOutputResult([], false);
            }

            _rebuilding = true;
            return new DevOutputResult(["Change detected. Rebuilding..."], false);
        }

        if (message.Contains("Build succeeded", StringComparison.OrdinalIgnoreCase)
            || message.StartsWith("Exited with", StringComparison.OrdinalIgnoreCase)
            || message.Equals("Started", StringComparison.OrdinalIgnoreCase))
        {
            return new DevOutputResult([], false);
        }

        return new DevOutputResult([message], false);
    }

    private static string? ExtractListeningUrl(string trimmed)
    {
        var marker = trimmed.IndexOf("Listening on ", StringComparison.OrdinalIgnoreCase);
        if (marker < 0)
        {
            return null;
        }

        var rest = trimmed[(marker + "Listening on ".Length)..].Trim();
        if (rest.Length == 0)
        {
            return null;
        }

        var space = rest.IndexOf(' ', StringComparison.Ordinal);
        return space >= 0 ? rest[..space] : rest;
    }

    private static string EraseAnsi(string value) => AnsiRegex().Replace(value, string.Empty);

    [GeneratedRegex(@"\x1B\[[0-?]*[ -/]*[@-~]")]
    private static partial Regex AnsiRegex();
}
