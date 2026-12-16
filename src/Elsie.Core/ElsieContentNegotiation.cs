using System.Globalization;

namespace Elsie;

/// <summary>
/// <c>Accept</c> header parsing (RFC 9110 §12.5.1) and content negotiation: media ranges,
/// q-values, wildcards, specificity, 406 selection and <c>Vary: Accept</c>.
/// </summary>
public static class ElsieAcceptNegotiation
{
    private readonly record struct MediaRange(string Type, string SubType, double Quality, int Specificity);

    /// <summary>True when <paramref name="contentType"/> is acceptable for the request Accept header.</summary>
    public static bool IsAcceptable(string? acceptHeader, string? contentType)
    {
        if (string.IsNullOrWhiteSpace(contentType) || string.IsNullOrWhiteSpace(acceptHeader))
        {
            return true;
        }

        var ranges = Parse(acceptHeader);
        return ranges.Count == 0 || (TryScore(ranges, contentType, out var quality, out _) && quality > 0);
    }

    /// <summary>
    /// Choose the best offered media type for the Accept header (highest q, then most specific).
    /// No Accept header (or one with no valid ranges) selects the first offered type. Returns false
    /// when the header matches none of the offered types.
    /// </summary>
    public static bool TrySelectBest(string? acceptHeader, IReadOnlyList<string> offered, out string? selected)
    {
        ArgumentNullException.ThrowIfNull(offered);
        selected = null;
        if (offered.Count == 0)
        {
            return false;
        }

        if (string.IsNullOrWhiteSpace(acceptHeader))
        {
            selected = offered[0];
            return true;
        }

        var ranges = Parse(acceptHeader);
        if (ranges.Count == 0)
        {
            selected = offered[0];
            return true;
        }

        var bestQuality = 0.0;
        var bestSpecificity = -1;
        foreach (var candidate in offered)
        {
            if (!TryScore(ranges, candidate, out var quality, out var specificity))
            {
                continue;
            }

            if (quality > bestQuality || (quality == bestQuality && quality > 0 && specificity > bestSpecificity))
            {
                bestQuality = quality;
                bestSpecificity = specificity;
                selected = candidate;
            }
        }

        if (bestQuality <= 0)
        {
            selected = null;
            return false;
        }

        return true;
    }

    /// <summary>
    /// Apply negotiation to a successful handler result: adds <c>Vary: Accept</c> when an Accept
    /// header was evaluated, and rewrites to 406 problem+json when the produced content type is
    /// not acceptable.
    /// </summary>
    public static ElsieResult Apply(ElsieRequest request, ElsieResult result)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(result);

        if (result.StatusCode is < 200 or >= 300 || string.IsNullOrEmpty(result.ContentType))
        {
            return result;
        }

        if (result.WebSocketHandler is not null)
        {
            return result;
        }

        var accept = request.GetHeader("Accept");
        if (string.IsNullOrWhiteSpace(accept))
        {
            return result;
        }

        var trimmed = accept.AsSpan().Trim();
        if (trimmed.SequenceEqual("*/*"))
        {
            return WithVaryAccept(result);
        }

        if (!IsAcceptable(accept, result.ContentType))
        {
            return ElsieResult.Problem(
                    406,
                    "Not Acceptable",
                    $"None of the representations matching Accept can be served (produced: {result.ContentType}).")
                .WithAddedHeader("Vary", "Accept");
        }

        return WithVaryAccept(result);
    }

    /// <summary>Same as <see cref="Apply"/> for a freshly created result that can be updated in place.</summary>
    internal static ElsieResult ApplyFresh(ElsieRequest request, ElsieResult result)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(result);

        if (result.StatusCode is < 200 or >= 300 || string.IsNullOrEmpty(result.ContentType))
        {
            return result;
        }

        if (result.WebSocketHandler is not null)
        {
            return result;
        }

        var accept = request.GetHeader("Accept");
        if (string.IsNullOrWhiteSpace(accept))
        {
            return result;
        }

        var trimmed = accept.AsSpan().Trim();
        if (trimmed.SequenceEqual("*/*"))
        {
            return WithVaryAcceptFresh(result);
        }

        if (!IsAcceptable(accept, result.ContentType))
        {
            return ElsieResult.Problem(
                    406,
                    "Not Acceptable",
                    $"None of the representations matching Accept can be served (produced: {result.ContentType}).")
                .AddHeaderInPlace("Vary", "Accept");
        }

        return WithVaryAcceptFresh(result);
    }

    private static ElsieResult WithVaryAcceptFresh(ElsieResult result)
    {
        if (result.HeaderBag is { } headers && headers.TryGetValues("Vary", out var values))
        {
            foreach (var value in values)
            {
                foreach (var part in value.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
                {
                    if (part.Equals("Accept", StringComparison.OrdinalIgnoreCase))
                    {
                        return result;
                    }
                }
            }
        }

        return result.AddHeaderInPlace("Vary", "Accept");
    }

    /// <summary>Adds the <c>Accept</c> token to <c>Vary</c> unless it is already present.</summary>
    public static ElsieResult WithVaryAccept(ElsieResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        if (result.HeaderBag is { } headers && headers.TryGetValues("Vary", out var values))
        {
            foreach (var value in values)
            {
                foreach (var part in value.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
                {
                    if (part.Equals("Accept", StringComparison.OrdinalIgnoreCase))
                    {
                        return result;
                    }
                }
            }
        }

        return result.WithAddedHeader("Vary", "Accept");
    }

    private static bool TryScore(List<MediaRange> ranges, string contentType, out double quality, out int specificity)
    {
        quality = 0;
        specificity = -1;
        var (type, subtype) = SplitMediaType(contentType);
        foreach (var range in ranges)
        {
            var typeMatch = range.Type == "*" || range.Type.Equals(type, StringComparison.OrdinalIgnoreCase);
            var subtypeMatch = range.SubType == "*" || range.SubType.Equals(subtype, StringComparison.OrdinalIgnoreCase);
            if (!typeMatch || !subtypeMatch)
            {
                continue;
            }

            if (range.Quality > quality || (range.Quality == quality && range.Specificity > specificity))
            {
                quality = range.Quality;
                specificity = range.Specificity;
            }
        }

        return specificity >= 0;
    }

    private static (string Type, string Subtype) SplitMediaType(string mediaType)
    {
        var semi = mediaType.IndexOf(';');
        if (semi >= 0)
        {
            mediaType = mediaType[..semi];
        }

        var slash = mediaType.IndexOf('/');
        if (slash <= 0 || slash == mediaType.Length - 1)
        {
            return (mediaType.Trim(), string.Empty);
        }

        return (mediaType[..slash].Trim(), mediaType[(slash + 1)..].Trim());
    }

    private static List<MediaRange> Parse(string header)
    {
        var list = new List<MediaRange>();
        foreach (var raw in header.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = raw.Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0)
            {
                continue;
            }

            var slash = parts[0].IndexOf('/');
            if (slash <= 0 || slash == parts[0].Length - 1)
            {
                continue;
            }

            var type = parts[0][..slash].Trim();
            var subtype = parts[0][(slash + 1)..].Trim();
            if (subtype == "*" && type != "*")
            {
                // "type/*" is valid; "*" alone as subtype with wildcard type is valid, "*/x" is not.
            }
            else if (type == "*" && subtype != "*")
            {
                continue;
            }

            var quality = 1.0;
            var parameters = 0;
            var valid = true;
            for (var i = 1; i < parts.Length; i++)
            {
                var eq = parts[i].IndexOf('=');
                if (eq <= 0)
                {
                    continue;
                }

                var name = parts[i][..eq].Trim();
                var value = parts[i][(eq + 1)..].Trim();
                if (name.Equals("q", StringComparison.OrdinalIgnoreCase))
                {
                    if (!double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out quality))
                    {
                        valid = false;
                        break;
                    }

                    quality = Math.Clamp(quality, 0.0, 1.0);
                }
                else
                {
                    parameters++;
                }
            }

            if (!valid)
            {
                continue;
            }

            var specificity = (type == "*" ? 0 : 2) + (subtype == "*" ? 0 : 1) + parameters;
            list.Add(new MediaRange(type, subtype, quality, specificity));
        }

        return list;
    }
}
