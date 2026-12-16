using System.Text;
using System.Text.Json;

namespace Elsie.Cli;

internal sealed record RouteEntry(string Method, string Path, string Handler, string? File);

internal static class RouteTableFormatter
{
    private static readonly string[] s_methodOrder = ["GET", "POST", "PUT", "PATCH", "DELETE", "HEAD", "OPTIONS"];

    private static readonly JsonSerializerOptions s_jsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    public static IReadOnlyList<RouteEntry> Sort(IEnumerable<RouteEntry> routes)
    {
        ArgumentNullException.ThrowIfNull(routes);
        return routes
            .OrderBy(static r => MethodRank(r.Method))
            .ThenBy(static r => r.Method, StringComparer.OrdinalIgnoreCase)
            .ThenBy(static r => r.Path, StringComparer.OrdinalIgnoreCase)
            .ThenBy(static r => r.Handler, StringComparer.OrdinalIgnoreCase)
            .ThenBy(static r => r.File ?? string.Empty, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    public static string FormatHuman(IReadOnlyList<RouteEntry> routes)
    {
        ArgumentNullException.ThrowIfNull(routes);
        var sorted = Sort(routes);
        if (sorted.Count == 0)
        {
            return "No routes found.";
        }

        var methodWidth = sorted.Max(static r => r.Method.Length);
        methodWidth = Math.Max(methodWidth, "METHOD".Length);
        var pathWidth = sorted.Max(static r => r.Path.Length);
        var handlerWidth = sorted.Max(static r => r.Handler.Length);
        pathWidth = Math.Max(pathWidth, "PATH".Length);
        handlerWidth = Math.Max(handlerWidth, "HANDLER".Length);

        var builder = new StringBuilder();
        builder.AppendLine($"Routes ({sorted.Count})");

        foreach (var group in sorted.GroupBy(static r => r.Method.ToUpperInvariant()))
        {
            builder.AppendLine();
            builder.AppendLine($"{group.Key} ({group.Count()})");
            builder.AppendLine(
                $"  {"METHOD".PadRight(methodWidth)}  {"PATH".PadRight(pathWidth)}  {"HANDLER".PadRight(handlerWidth)}  FILE");
            foreach (var route in group)
            {
                builder.AppendLine(
                    $"  {route.Method.ToUpperInvariant().PadRight(methodWidth)}  {route.Path.PadRight(pathWidth)}  {route.Handler.PadRight(handlerWidth)}  {route.File ?? "-"}");
            }
        }

        return builder.ToString().TrimEnd();
    }

    public static string FormatJson(IReadOnlyList<RouteEntry> routes)
    {
        ArgumentNullException.ThrowIfNull(routes);
        return JsonSerializer.Serialize(Sort(routes), s_jsonOptions);
    }

    private static int MethodRank(string method)
    {
        for (var i = 0; i < s_methodOrder.Length; i++)
        {
            if (string.Equals(s_methodOrder[i], method, StringComparison.OrdinalIgnoreCase))
            {
                return i;
            }
        }

        return s_methodOrder.Length;
    }
}
