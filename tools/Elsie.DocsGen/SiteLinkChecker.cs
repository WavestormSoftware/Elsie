using System.Text.RegularExpressions;

namespace Elsie.DocsGen;

/// <summary>Finds broken internal links in generated site HTML files.</summary>
public static partial class SiteLinkChecker
{
    public static IReadOnlyList<string> FindBrokenLinks(string siteRoot)
    {
        var root = Path.GetFullPath(siteRoot);
        var broken = new List<string>();
        if (!Directory.Exists(root))
        {
            return ["Site directory does not exist: " + root];
        }

        foreach (var htmlFile in Directory.EnumerateFiles(root, "*.html", SearchOption.AllDirectories)
                     .OrderBy(path => path, StringComparer.Ordinal))
        {
            var content = File.ReadAllText(htmlFile);
            var relativeFile = Path.GetRelativePath(root, htmlFile).Replace('\\', '/');
            foreach (Match match in HrefRegex().Matches(content))
            {
                var href = System.Net.WebUtility.HtmlDecode(match.Groups[1].Value).Trim();
                if (href.Length == 0 || LinkRewriter.IsExternalOrSpecial(href))
                {
                    continue;
                }

                var withoutFragment = href.Split('#', 2)[0];
                var pathOnly = withoutFragment.Split('?', 2)[0];
                if (pathOnly.Length == 0)
                {
                    continue;
                }

                string decoded;
                try
                {
                    decoded = Uri.UnescapeDataString(pathOnly);
                }
                catch (UriFormatException)
                {
                    decoded = pathOnly;
                }

                var target = decoded.StartsWith('/')
                    ? Path.Combine(root, decoded.TrimStart('/').Replace('/', Path.DirectorySeparatorChar))
                    : Path.Combine(Path.GetDirectoryName(htmlFile)!, decoded.Replace('/', Path.DirectorySeparatorChar));

                target = Path.GetFullPath(target);
                if (!target.StartsWith(root, StringComparison.Ordinal))
                {
                    broken.Add($"{relativeFile}: {href} (outside site)");
                    continue;
                }

                if (!File.Exists(target) && !Directory.Exists(target))
                {
                    broken.Add($"{relativeFile}: {href} (missing {(Path.GetRelativePath(root, target).Replace('\\', '/'))})");
                    continue;
                }

                if (Directory.Exists(target) && !File.Exists(Path.Combine(target, "index.html")))
                {
                    broken.Add($"{relativeFile}: {href} (directory has no index.html)");
                }
            }
        }

        return broken;
    }

    [GeneratedRegex("href\\s*=\\s*\"([^\"]*)\"", RegexOptions.IgnoreCase)]
    private static partial Regex HrefRegex();
}
