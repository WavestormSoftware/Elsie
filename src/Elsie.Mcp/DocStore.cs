using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;

namespace Elsie.Mcp;

internal sealed class DocPage
{
    public required string Path { get; init; }
    public required string Title { get; init; }
    public required string Description { get; init; }
    public required string Markdown { get; init; }
    public required string PlainText { get; init; }
    public required bool IsGuide { get; init; }
}

internal sealed partial class DocStore
{
    private const string DocsPrefix = "Elsie.Mcp.Docs.docs.";
    private const string GuidePrefix = "Elsie.Mcp.Docs.guide.";

    private readonly List<DocPage> _pages;
    private readonly Dictionary<string, DocPage> _byPath;

    private DocStore(List<DocPage> pages, Dictionary<string, DocPage> byPath)
    {
        _pages = pages;
        _byPath = byPath;
    }

    public IReadOnlyList<DocPage> Pages => _pages;

    public static DocStore Load(Assembly assembly)
    {
        var pages = new List<DocPage>();
        foreach (var resourceName in assembly.GetManifestResourceNames().OrderBy(name => name, StringComparer.Ordinal))
        {
            string path;
            bool isGuide;
            if (resourceName.StartsWith(GuidePrefix, StringComparison.Ordinal))
            {
                path = "docs/guide/" + resourceName[GuidePrefix.Length..];
                isGuide = true;
            }
            else if (resourceName.StartsWith(DocsPrefix, StringComparison.Ordinal))
            {
                path = "docs/" + resourceName[DocsPrefix.Length..];
                isGuide = false;
            }
            else
            {
                continue;
            }

            var markdown = ResourceReader.ReadText(assembly, resourceName);
            var title = ExtractTitle(markdown, Path.GetFileNameWithoutExtension(path));
            pages.Add(new DocPage
            {
                Path = path,
                Title = title,
                Description = ExtractDescription(markdown),
                Markdown = markdown,
                PlainText = ToPlainText(markdown),
                IsGuide = isGuide,
            });
        }

        pages.Sort((a, b) => StringComparer.Ordinal.Compare(a.Path, b.Path));
        var byPath = new Dictionary<string, DocPage>(StringComparer.OrdinalIgnoreCase);
        foreach (var page in pages)
        {
            byPath[page.Path] = page;
        }

        return new DocStore(pages, byPath);
    }

    public DocPage? FindPage(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return null;
        }

        var normalized = path.Trim().Replace('\\', '/');
        while (normalized.StartsWith("./", StringComparison.Ordinal))
        {
            normalized = normalized[2..];
        }

        normalized = normalized.TrimStart('/');
        if (normalized.Contains("..", StringComparison.Ordinal))
        {
            return null;
        }

        if (normalized.EndsWith(".html", StringComparison.OrdinalIgnoreCase))
        {
            normalized = normalized[..^5] + ".md";
        }

        var candidates = new List<string> { normalized };
        if (!normalized.StartsWith("docs/", StringComparison.OrdinalIgnoreCase))
        {
            candidates.Add("docs/" + normalized);
            if (!normalized.StartsWith("guide/", StringComparison.OrdinalIgnoreCase))
            {
                candidates.Add("docs/guide/" + normalized);
            }
        }

        foreach (var candidate in candidates)
        {
            if (_byPath.TryGetValue(candidate, out var page))
            {
                return page;
            }

            if (!candidate.EndsWith(".md", StringComparison.OrdinalIgnoreCase)
                && _byPath.TryGetValue(candidate + ".md", out var withExtension))
            {
                return withExtension;
            }
        }

        if (!normalized.Contains('/', StringComparison.Ordinal))
        {
            var matches = _pages
                .Where(page => string.Equals(Path.GetFileName(page.Path), normalized, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(Path.GetFileNameWithoutExtension(page.Path), normalized, StringComparison.OrdinalIgnoreCase))
                .ToList();
            if (matches.Count == 1)
            {
                return matches[0];
            }
        }

        return null;
    }

    public string Search(string query, int limit)
    {
        var terms = SplitTerms(query);
        if (terms.Count == 0)
        {
            throw new ToolExecutionException("Query must contain at least one search term.");
        }

        var queryLower = query.Trim().ToLowerInvariant();
        var scored = new List<(DocPage Page, double Score)>();
        foreach (var page in _pages)
        {
            var title = page.Title.ToLowerInvariant();
            var path = page.Path.ToLowerInvariant();
            var description = page.Description.ToLowerInvariant();
            var body = page.PlainText.ToLowerInvariant();

            double score = 0;
            if (title == queryLower)
            {
                score += 120;
            }
            else if (title.StartsWith(queryLower, StringComparison.Ordinal))
            {
                score += 75;
            }
            else if (title.Contains(queryLower, StringComparison.Ordinal))
            {
                score += 55;
            }

            if (path.Contains(queryLower, StringComparison.Ordinal))
            {
                score += 35;
            }

            if (description.Contains(queryLower, StringComparison.Ordinal))
            {
                score += 20;
            }

            var matchedTerms = 0;
            foreach (var term in terms)
            {
                var termScore = 0;
                if (title.Contains(term, StringComparison.Ordinal))
                {
                    termScore += 35;
                }

                if (path.Contains(term, StringComparison.Ordinal))
                {
                    termScore += 18;
                }

                if (description.Contains(term, StringComparison.Ordinal))
                {
                    termScore += 10;
                }

                var occurrences = CountOccurrences(body, term, 8);
                if (occurrences > 0)
                {
                    termScore += 6 + (occurrences * 2);
                }

                if (termScore > 0)
                {
                    matchedTerms++;
                }

                score += termScore;
            }

            if (matchedTerms == terms.Count)
            {
                score += 90;
            }
            else if (matchedTerms == 0)
            {
                continue;
            }

            if (page.IsGuide)
            {
                score += 2;
            }

            if (score > 0)
            {
                scored.Add((page, score));
            }
        }

        if (scored.Count == 0)
        {
            return $"No Elsie docs pages matched \"{query.Trim()}\". Try a broader query such as \"routing\", \"antiforgery\", or \"data migrations\".";
        }

        var results = scored
            .OrderByDescending(item => item.Score)
            .ThenBy(item => item.Page.Path, StringComparer.Ordinal)
            .Take(limit)
            .ToList();

        var builder = new StringBuilder();
        builder.Append("Found ").Append(results.Count).Append(" page(s) for \"").Append(query.Trim()).Append("\":\n\n");
        for (var i = 0; i < results.Count; i++)
        {
            var page = results[i].Page;
            builder.Append(i + 1).Append(". **").Append(page.Title).Append("** — `").Append(page.Path).Append("`\n");
            builder.Append("   ").Append(BuildSnippet(page, terms)).Append("\n\n");
        }

        builder.Append("Use elsie_get_doc with a page path to read the full Markdown.");
        return builder.ToString();
    }

    public string? GetFirstCodeBlock(string docPath, string? containing = null)
    {
        var page = FindPage(docPath);
        if (page is null)
        {
            return null;
        }

        var lines = page.Markdown.Split('\n');
        var index = 0;
        while (index < lines.Length)
        {
            var line = lines[index];
            var trimmed = line.TrimStart();
            if (trimmed.Length < 3 || trimmed[0] is not ('`' or '~'))
            {
                index++;
                continue;
            }

            var fenceChar = trimmed[0];
            var fenceLength = 0;
            while (fenceLength < trimmed.Length && trimmed[fenceLength] == fenceChar)
            {
                fenceLength++;
            }

            if (fenceLength < 3)
            {
                index++;
                continue;
            }

            var block = new List<string> { line };
            var content = new StringBuilder();
            index++;
            while (index < lines.Length)
            {
                var current = lines[index];
                block.Add(current);
                index++;
                var currentTrimmed = current.TrimStart();
                if (currentTrimmed.Length >= fenceLength
                    && currentTrimmed[0] == fenceChar
                    && currentTrimmed.TakeWhile(ch => ch == fenceChar).Count() >= fenceLength
                    && currentTrimmed.Trim(fenceChar).Trim().Length == 0)
                {
                    break;
                }

                content.AppendLine(current);
            }

            if (containing is null || content.ToString().Contains(containing, StringComparison.OrdinalIgnoreCase))
            {
                return string.Join('\n', block);
            }
        }

        return null;
    }

    public string BuildRouteExamples(string dataVersionNote)
    {
        var builder = new StringBuilder();
        builder.Append("# Elsie canonical examples\n\n");
        builder.Append(dataVersionNote).Append('\n');
        builder.Append("Taken from the bundled Markdown documentation.\n\n");
        AppendExample(builder, "Handler", "ElsieModule routes, parameter binding, and results", "docs/guide/routing-and-handlers.md", containing: null);
        AppendExample(builder, "Middleware", "App and module middleware pipelines", "docs/guide/routing-and-handlers.md", containing: ".Use(async (ctx, next)");
        AppendExample(builder, "View", "Fluid/Liquid views with Elsie.Views", "docs/guide/views-and-templates.md", containing: "AddElsieViews");
        AppendExample(builder, "Form", "Form binding, antiforgery, and DataAnnotations validation", "docs/guide/forms-and-antiforgery.md", containing: "BindFormAsync");
        AppendExample(builder, "Session", "Server-side sessions and flash messages", "docs/guide/sessions-and-flash.md", containing: "AddElsieSession");
        AppendExample(builder, "Data", "Elsie.Data, mapping, transactions, and migrations", "docs/guide/data-and-migrations.md", containing: "AddElsieData");
        AppendExample(builder, "Background job", "Background queue, workers, and recurring jobs", "docs/guide/background-jobs.md", containing: "BackgroundJobs");
        return builder.ToString().TrimEnd('\n') + "\n";
    }

    private void AppendExample(StringBuilder builder, string label, string description, string path, string? containing)
    {
        builder.Append("## ").Append(label).Append(" — ").Append(description).Append("\n\n");
        builder.Append("Source: `").Append(path).Append("`\n\n");
        var block = GetFirstCodeBlock(path, containing);
        if (block is null)
        {
            builder.Append("(The bundled docs currently do not contain this example.)\n\n");
            return;
        }

        builder.Append(block).Append("\n\n");
    }

    private static string BuildSnippet(DocPage page, IReadOnlyList<string> terms)
    {
        var source = page.PlainText;
        var matchIndex = -1;
        foreach (var term in terms)
        {
            var found = source.IndexOf(term, StringComparison.OrdinalIgnoreCase);
            if (found >= 0 && (matchIndex < 0 || found < matchIndex))
            {
                matchIndex = found;
            }
        }

        if (matchIndex < 0)
        {
            return page.Description;
        }

        const int window = 220;
        var start = Math.Max(0, matchIndex - 90);
        var length = Math.Min(window, source.Length - start);
        var snippet = source.Substring(start, length).Trim();
        if (start > 0)
        {
            snippet = "…" + snippet;
        }

        if (start + length < source.Length)
        {
            snippet += "…";
        }

        return snippet;
    }

    private static List<string> SplitTerms(string query) =>
        query.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
            .Select(term => term.Trim().Trim('"', '\'', '.', ',', '?', '!').ToLowerInvariant())
            .Where(term => term.Length > 0)
            .Distinct(StringComparer.Ordinal)
            .ToList();

    private static int CountOccurrences(string haystack, string needle, int max)
    {
        var count = 0;
        var index = 0;
        while (count < max)
        {
            var found = haystack.IndexOf(needle, index, StringComparison.Ordinal);
            if (found < 0)
            {
                break;
            }

            count++;
            index = found + needle.Length;
        }

        return count;
    }

    internal static string ExtractTitle(string markdown, string fallback)
    {
        var inFence = false;
        foreach (var line in markdown.Split('\n'))
        {
            var trimmed = line.TrimStart();
            if (trimmed.StartsWith("```", StringComparison.Ordinal) || trimmed.StartsWith("~~~", StringComparison.Ordinal))
            {
                inFence = !inFence;
                continue;
            }

            if (inFence)
            {
                continue;
            }

            if (trimmed.StartsWith("# ", StringComparison.Ordinal))
            {
                var title = trimmed[2..].Trim().TrimEnd('#').Trim();
                if (title.Length > 0)
                {
                    return StripInline(title);
                }
            }
        }

        return fallback;
    }

    internal static string ExtractDescription(string markdown)
    {
        var inFence = false;
        var paragraph = new List<string>();
        foreach (var line in markdown.Split('\n'))
        {
            var trimmed = line.Trim();
            if (trimmed.StartsWith("```", StringComparison.Ordinal) || trimmed.StartsWith("~~~", StringComparison.Ordinal))
            {
                inFence = !inFence;
                if (paragraph.Count > 0)
                {
                    break;
                }

                continue;
            }

            if (inFence)
            {
                continue;
            }

            if (trimmed.Length == 0)
            {
                if (paragraph.Count > 0)
                {
                    break;
                }

                continue;
            }

            if (trimmed.StartsWith('#') || trimmed.StartsWith('>') || trimmed.StartsWith('-') || trimmed.StartsWith('*') || trimmed.StartsWith('|'))
            {
                if (paragraph.Count > 0)
                {
                    break;
                }

                continue;
            }

            paragraph.Add(trimmed);
        }

        var text = NormalizeWhitespace(StripInline(string.Join(' ', paragraph)));
        return text.Length <= 180 ? text : text[..177] + "...";
    }

    internal static string ToPlainText(string markdown)
    {
        var builder = new StringBuilder(markdown.Length);
        var inFence = false;
        foreach (var line in markdown.Split('\n'))
        {
            var trimmed = line.Trim();
            if (trimmed.StartsWith("```", StringComparison.Ordinal) || trimmed.StartsWith("~~~", StringComparison.Ordinal))
            {
                inFence = !inFence;
                continue;
            }

            if (!inFence)
            {
                if (trimmed.Length == 0)
                {
                    builder.Append(' ');
                    continue;
                }

                var heading = trimmed.TrimStart('#');
                if (heading.Length != trimmed.Length)
                {
                    builder.Append(StripInline(heading.Trim())).Append(' ');
                    continue;
                }

                if (trimmed.StartsWith('|'))
                {
                    builder.Append(trimmed.Replace("|", " ", StringComparison.Ordinal)).Append(' ');
                    continue;
                }
            }

            builder.Append(trimmed).Append(' ');
        }

        return NormalizeWhitespace(StripInline(builder.ToString()));
    }

    private static string StripInline(string text)
    {
        var value = LinkRegex().Replace(text, "$1");
        value = value.Replace("**", string.Empty, StringComparison.Ordinal)
            .Replace("__", string.Empty, StringComparison.Ordinal)
            .Replace("`", string.Empty, StringComparison.Ordinal);
        return value;
    }

    private static string NormalizeWhitespace(string value) =>
        WhitespaceRegex().Replace(value, " ").Trim();

    [GeneratedRegex(@"\[([^\]]*)\]\([^)]*\)")]
    private static partial Regex LinkRegex();

    [GeneratedRegex(@"\s+")]
    private static partial Regex WhitespaceRegex();
}
