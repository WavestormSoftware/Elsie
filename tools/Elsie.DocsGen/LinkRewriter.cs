namespace Elsie.DocsGen;

/// <summary>Rewrites Markdown source links to static site URLs, repository links, or leaves external links alone.</summary>
public static class LinkRewriter
{
    public const string RepositoryBase = "https://github.com/WavestormSoftware/Elsie";

    /// <summary>
    /// Rewrites a link from a Markdown source file into a site URL or repository URL.
    /// </summary>
    /// <param name="link">The original Markdown link destination.</param>
    /// <param name="sourceRepoPath">Repository-relative source Markdown path (for example docs/guide/getting-started.md).</param>
    /// <param name="currentOutputPath">Site-relative output path of the page being rendered (for example guide/getting-started.html).</param>
    /// <param name="pageMap">Map of repository-relative source paths (Markdown and static assets) to site-relative output paths.</param>
    /// <param name="repositoryRoot">Absolute path to the repository root, used to check whether other linked files exist.</param>
    public static string Rewrite(
        string link,
        string sourceRepoPath,
        string currentOutputPath,
        IReadOnlyDictionary<string, string> pageMap,
        string? repositoryRoot = null)
    {
        if (string.IsNullOrWhiteSpace(link))
        {
            return link;
        }

        var trimmed = link.Trim();

        if (IsExternalOrSpecial(trimmed))
        {
            return trimmed;
        }

        var hashIndex = trimmed.IndexOf('#');
        var fragment = hashIndex >= 0 ? trimmed[hashIndex..] : string.Empty;
        var withoutFragment = hashIndex >= 0 ? trimmed[..hashIndex] : trimmed;
        var queryIndex = withoutFragment.IndexOf('?');
        var query = queryIndex >= 0 ? withoutFragment[queryIndex..] : string.Empty;
        var pathPart = queryIndex >= 0 ? withoutFragment[..queryIndex] : withoutFragment;

        if (pathPart.Length == 0)
        {
            return fragment.Length > 0 ? fragment : trimmed;
        }

        var decoded = pathPart;
        try
        {
            decoded = Uri.UnescapeDataString(pathPart);
        }
        catch (UriFormatException)
        {
            // keep literal path
        }

        string normalized;
        if (decoded.StartsWith('/'))
        {
            normalized = NormalizeRepoPath(decoded.TrimStart('/'));
        }
        else
        {
            var sourceDirectory = sourceRepoPath.Contains('/') ? sourceRepoPath[..(sourceRepoPath.LastIndexOf('/') + 1)] : string.Empty;
            normalized = NormalizeRepoPath(sourceDirectory + decoded);
        }

        if (pageMap.TryGetValue(normalized, out var targetOutput))
        {
            var relative = RelativeUrl(currentOutputPath, targetOutput);
            return relative + query + fragment;
        }

        // A source Markdown link may point at a directory index or a page already expressed with .md.
        if (!normalized.Contains('.') || normalized.EndsWith(".md", StringComparison.OrdinalIgnoreCase))
        {
            var candidate = normalized.TrimEnd('/');
            if (pageMap.TryGetValue(candidate, out var candidateOutput))
            {
                return RelativeUrl(currentOutputPath, candidateOutput) + query + fragment;
            }

            if (pageMap.TryGetValue(candidate + ".md", out candidateOutput))
            {
                return RelativeUrl(currentOutputPath, candidateOutput) + query + fragment;
            }

            if (pageMap.TryGetValue(candidate + "/index.md", out candidateOutput))
            {
                return RelativeUrl(currentOutputPath, candidateOutput) + query + fragment;
            }
        }

        // Non-site repository files (samples, README, CHANGELOG, etc.) link to GitHub instead of becoming dead links.
        if (repositoryRoot is not null && !string.IsNullOrEmpty(normalized))
        {
            var candidate = normalized.TrimEnd('/');
            var absolute = Path.GetFullPath(Path.Combine(repositoryRoot, candidate.Replace('/', Path.DirectorySeparatorChar)));
            var rootFull = Path.GetFullPath(repositoryRoot);
            if (absolute.StartsWith(rootFull, StringComparison.Ordinal) && (File.Exists(absolute) || Directory.Exists(absolute)))
            {
                var kind = Directory.Exists(absolute) ? "tree" : "blob";
                return $"{RepositoryBase}/{kind}/main/{EscapeUrlPath(candidate)}{query}{fragment}";
            }
        }

        // Unknown relative Mermaid link: leave untouched so the broken-link check reports it.
        return trimmed;
    }

    public static string RelativeUrl(string fromOutputPath, string toOutputPath)
    {
        var fromDirectory = fromOutputPath.Contains('/') ? fromOutputPath[..fromOutputPath.LastIndexOf('/')] : string.Empty;
        var fromParts = fromDirectory.Length == 0 ? [] : fromDirectory.Split('/');
        var toParts = toOutputPath.Split('/');
        var common = 0;
        while (common < fromParts.Length && common < toParts.Length - 1 && fromParts[common] == toParts[common])
        {
            common++;
        }

        var builder = new List<string>();
        for (var i = common; i < fromParts.Length; i++)
        {
            builder.Add("..");
        }

        for (var i = common; i < toParts.Length; i++)
        {
            builder.Add(toParts[i]);
        }

        return builder.Count == 0 ? toOutputPath : string.Join('/', builder);
    }

    public static bool IsExternalOrSpecial(string link)
    {
        if (link.StartsWith('#'))
        {
            return true;
        }

        if (link.StartsWith("//", StringComparison.Ordinal))
        {
            return true;
        }

        return link.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
            || link.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
            || link.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase)
            || link.StartsWith("tel:", StringComparison.OrdinalIgnoreCase)
            || link.StartsWith("data:", StringComparison.OrdinalIgnoreCase)
            || link.StartsWith("javascript:", StringComparison.OrdinalIgnoreCase);
    }

    public static string NormalizeRepoPath(string path)
    {
        var parts = new List<string>();
        foreach (var segment in path.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            if (segment == ".")
            {
                continue;
            }

            if (segment == "..")
            {
                if (parts.Count > 0)
                {
                    parts.RemoveAt(parts.Count - 1);
                }

                continue;
            }

            parts.Add(segment);
        }

        return string.Join('/', parts);
    }

    private static string EscapeUrlPath(string path)
    {
        return string.Join('/', path.Split('/').Select(segment => Uri.EscapeDataString(segment)));
    }
}
