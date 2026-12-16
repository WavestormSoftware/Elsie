namespace Elsie.Web.Hosting;

/// <summary>
/// Canonicalizes request paths at the host boundary (no filesystem, no percent-decode).
/// </summary>
internal static class PathNormalizer
{
    /// <summary>
    /// Collapse duplicate slashes, resolve <c>.</c>/<c>..</c> textually, reject <c>\</c>/<c>\0</c>
    /// and root escape. Does not percent-decode.
    /// </summary>
    public static string Canonicalize(string path)
    {
        if (string.IsNullOrEmpty(path))
        {
            return "/";
        }

        var simple = path[0] == '/' && path.Length > 1 && path[^1] != '/';
        for (var i = 0; i < path.Length; i++)
        {
            var c = path[i];
            if (c is '\\' or '\0')
            {
                throw new InvalidOperationException("Invalid path.");
            }

            if (!simple)
            {
                continue;
            }

            if (c == '/' && i + 1 < path.Length && path[i + 1] == '/')
            {
                simple = false;
            }
            else if (c == '.' && (i == 0 || path[i - 1] == '/'))
            {
                var next = i + 1;
                if (next == path.Length || path[next] == '/' ||
                    (path[next] == '.' && (next + 1 == path.Length || path[next + 1] == '/')))
                {
                    simple = false;
                }
            }
        }

        if (simple)
        {
            return path;
        }

        // Split on '/' — empty segments from leading/duplicate/trailing slashes are skipped.
        var parts = path.Split('/', StringSplitOptions.None);
        var stack = new List<string>(parts.Length);
        foreach (var part in parts)
        {
            if (part.Length == 0 || part == ".")
            {
                continue;
            }

            if (part == "..")
            {
                if (stack.Count == 0)
                {
                    throw new InvalidOperationException("Invalid path.");
                }

                stack.RemoveAt(stack.Count - 1);
                continue;
            }

            stack.Add(part);
        }

        if (stack.Count == 0)
        {
            return "/";
        }

        return "/" + string.Join('/', stack);
    }
}
