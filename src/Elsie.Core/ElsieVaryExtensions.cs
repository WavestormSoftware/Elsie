namespace Elsie;

/// <summary>Vary header helpers that merge tokens instead of replacing existing values.</summary>
public static class ElsieVaryExtensions
{
    /// <summary>
    /// Append one or more tokens to the response <c>Vary</c> header. Existing tokens are kept,
    /// duplicates are removed (case-insensitive), and tokens may be given separately or as a
    /// comma-separated list.
    /// </summary>
    public static ElsieResult WithVary(this ElsieResult result, params string[] tokens)
    {
        ArgumentNullException.ThrowIfNull(result);
        ArgumentNullException.ThrowIfNull(tokens);

        var existing = new List<string>();
        if (result.Headers.TryGetValues("Vary", out var values))
        {
            foreach (var value in values)
            {
                AddTokens(existing, value);
            }
        }

        foreach (var token in tokens)
        {
            AddTokens(existing, token);
        }

        return existing.Count == 0
            ? result
            : result.WithHeader("Vary", string.Join(", ", existing));
    }

    private static void AddTokens(List<string> target, string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return;
        }

        foreach (var part in raw.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            if (!target.Contains(part, StringComparer.OrdinalIgnoreCase))
            {
                target.Add(part);
            }
        }
    }
}
