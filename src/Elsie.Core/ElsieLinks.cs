using System.Text;

namespace Elsie;

/// <summary>An RFC 8288 web link (<c>Link: &lt;uri&gt;; rel="…"</c>).</summary>
public sealed record ElsieLink(string Uri, string Rel, string? Title = null, string? Type = null, string? Hreflang = null)
{
    /// <summary>Format this link as one <c>Link</c> header value.</summary>
    public string ToHeaderValue()
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(Uri);
        ArgumentException.ThrowIfNullOrWhiteSpace(Rel);
        var sb = new StringBuilder();
        sb.Append('<').Append(Uri).Append('>');
        sb.Append("; rel=\"").Append(Escape(Rel)).Append('"');
        if (!string.IsNullOrWhiteSpace(Type))
        {
            sb.Append("; type=\"").Append(Escape(Type!)).Append('"');
        }

        if (!string.IsNullOrWhiteSpace(Title))
        {
            sb.Append("; title=\"").Append(Escape(Title!)).Append('"');
        }

        if (!string.IsNullOrWhiteSpace(Hreflang))
        {
            sb.Append("; hreflang=\"").Append(Escape(Hreflang!)).Append('"');
        }

        return sb.ToString();
    }

    private static string Escape(string value) =>
        value.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal);
}

/// <summary>RFC 8288 <c>Link</c> header formatting and parsing.</summary>
public static class ElsieLinks
{
    /// <summary>Format links as one header value (comma separated).</summary>
    public static string Format(IEnumerable<ElsieLink> links)
    {
        ArgumentNullException.ThrowIfNull(links);
        return string.Join(", ", links.Select(static l => l.ToHeaderValue()));
    }

    /// <summary>Parse a <c>Link</c> header value into links (tolerant: malformed entries are skipped).</summary>
    public static IReadOnlyList<ElsieLink> Parse(string? header)
    {
        if (string.IsNullOrWhiteSpace(header))
        {
            return [];
        }

        var links = new List<ElsieLink>();
        foreach (var part in SplitTopLevel(header))
        {
            var text = part.Trim();
            if (text.Length == 0 || text[0] != '<')
            {
                continue;
            }

            var close = text.IndexOf('>');
            if (close <= 1)
            {
                continue;
            }

            var uri = text[1..close];
            string? rel = null;
            string? title = null;
            string? type = null;
            string? hreflang = null;
            foreach (var parameter in text[(close + 1)..].Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
            {
                var eq = parameter.IndexOf('=');
                if (eq <= 0)
                {
                    continue;
                }

                var name = parameter[..eq].Trim();
                var value = parameter[(eq + 1)..].Trim().Trim('"');
                switch (name.ToLowerInvariant())
                {
                    case "rel":
                        rel = value;
                        break;
                    case "title":
                        title = value;
                        break;
                    case "type":
                        type = value;
                        break;
                    case "hreflang":
                        hreflang = value;
                        break;
                }
            }

            if (!string.IsNullOrWhiteSpace(rel))
            {
                links.Add(new ElsieLink(uri, rel, title, type, hreflang));
            }
        }

        return links;
    }

    private static IEnumerable<string> SplitTopLevel(string header)
    {
        var start = 0;
        var inQuotes = false;
        for (var i = 0; i < header.Length; i++)
        {
            var c = header[i];
            if (c == '"' && (i == 0 || header[i - 1] != '\\'))
            {
                inQuotes = !inQuotes;
            }
            else if (c == ',' && !inQuotes)
            {
                yield return header[start..i];
                start = i + 1;
            }
        }

        yield return header[start..];
    }
}

/// <summary>Fluent <c>Link</c> header helpers on results.</summary>
public static class ElsieLinkResultExtensions
{
    /// <summary>Append one web link to the response <c>Link</c> header.</summary>
    public static ElsieResult WithLink(this ElsieResult result, string uri, string rel, string? title = null, string? type = null)
    {
        ArgumentNullException.ThrowIfNull(result);
        return result.WithAddedHeader("Link", new ElsieLink(uri, rel, title, type).ToHeaderValue());
    }

    /// <summary>Append several web links to the response <c>Link</c> header.</summary>
    public static ElsieResult WithLinks(this ElsieResult result, params ElsieLink[] links)
    {
        ArgumentNullException.ThrowIfNull(result);
        ArgumentNullException.ThrowIfNull(links);
        foreach (var link in links)
        {
            result = result.WithAddedHeader("Link", link.ToHeaderValue());
        }

        return result;
    }
}
