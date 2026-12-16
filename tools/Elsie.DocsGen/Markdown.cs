using System.Text;
using System.Text.RegularExpressions;

namespace Elsie.DocsGen;

/// <summary>A small, self-contained Markdown renderer for the Elsie documentation site.</summary>
public sealed partial class MarkdownRenderer
{
    private readonly Func<string, string>? _rewriteLink;

    public MarkdownRenderer(Func<string, string>? rewriteLink = null)
    {
        _rewriteLink = rewriteLink;
    }

    public string Render(string markdown)
    {
        var state = new RenderState(_rewriteLink);
        return state.RenderDocument(markdown);
    }

    /// <summary>Extracts the first level-one heading as plain text.</summary>
    public static string ExtractTitle(string markdown, string fallback)
    {
        var lines = SplitLines(markdown);
        var inFence = false;
        char fenceChar = '\0';
        var fenceLength = 0;
        foreach (var line in lines)
        {
            if (TryFenceStart(line, out var fence))
            {
                if (!inFence)
                {
                    inFence = true;
                    fenceChar = fence.Character;
                    fenceLength = fence.Length;
                }
                else if (fence.Character == fenceChar && fence.Length >= fenceLength)
                {
                    inFence = false;
                }

                continue;
            }

            if (inFence)
            {
                continue;
            }

            var trimmed = line.TrimStart();
            if (trimmed.StartsWith("# ", StringComparison.Ordinal) && !trimmed.StartsWith("##", StringComparison.Ordinal))
            {
                var title = trimmed[2..].Trim().TrimEnd('#').Trim();
                if (title.Length > 0)
                {
                    return StripInlineMarkup(title);
                }
            }
        }

        return fallback;
    }

    /// <summary>Returns plain text for the opening paragraph(s) of a Markdown document.</summary>
    public static string ExtractDescription(string markdown, int maxLength = 180)
    {
        var lines = SplitLines(markdown);
        var inFence = false;
        var paragraph = new List<string>();
        foreach (var line in lines)
        {
            if (TryFenceStart(line, out _))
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

            var trimmed = line.Trim();
            if (trimmed.Length == 0)
            {
                if (paragraph.Count > 0)
                {
                    break;
                }

                continue;
            }

            if (trimmed.StartsWith('#') || trimmed.StartsWith('>') || trimmed.StartsWith('-') || trimmed.StartsWith('*') || trimmed.StartsWith('|') || trimmed.StartsWith("```", StringComparison.Ordinal))
            {
                if (paragraph.Count > 0)
                {
                    break;
                }

                continue;
            }

            paragraph.Add(trimmed);
        }

        var text = StripInlineMarkup(string.Join(' ', paragraph)).Trim();
        if (text.Length > maxLength)
        {
            text = text[..(maxLength - 1)].TrimEnd() + "…";
        }

        return text;
    }

    public static string Slugify(string text)
    {
        var builder = new StringBuilder();
        var previousDash = false;
        foreach (var ch in text.ToLowerInvariant())
        {
            if (char.IsLetterOrDigit(ch))
            {
                builder.Append(ch);
                previousDash = false;
            }
            else if (ch is ' ' or '-' or '_' or '/' or '.' or ':' or '(' or ')' or '\'')
            {
                if (!previousDash && builder.Length > 0)
                {
                    builder.Append('-');
                    previousDash = true;
                }
            }
        }

        var result = builder.ToString().Trim('-');
        return result.Length == 0 ? "section" : result;
    }

    public static string StripInlineMarkup(string text)
    {
        var value = text;
        value = LinkRegex().Replace(value, "$1");
        value = Regex.Replace(value, @"`+([^`]*)`+", "$1");
        value = value.Replace("**", string.Empty, StringComparison.Ordinal)
            .Replace("__", string.Empty, StringComparison.Ordinal)
            .Replace("~~", string.Empty, StringComparison.Ordinal)
            .Replace("*", string.Empty, StringComparison.Ordinal);
        value = Regex.Replace(value, @"<https?://[^>]+>", m => m.Value.Trim('<', '>'));
        value = Regex.Replace(value, @"<[^>]+>", string.Empty);
        value = System.Net.WebUtility.HtmlDecode(value);
        return value.Trim();
    }

    public static string EscapeHtml(string value)
    {
        if (value.Length == 0)
        {
            return value;
        }

        var builder = new StringBuilder(value.Length + 16);
        foreach (var ch in value)
        {
            switch (ch)
            {
                case '&':
                    builder.Append("&amp;");
                    break;
                case '<':
                    builder.Append("&lt;");
                    break;
                case '>':
                    builder.Append("&gt;");
                    break;
                case '"':
                    builder.Append("&quot;");
                    break;
                default:
                    builder.Append(ch);
                    break;
            }
        }

        return builder.ToString();
    }

    private static string EscapeTextPreservingEntities(string value)
    {
        if (value.Length == 0)
        {
            return value;
        }

        var builder = new StringBuilder(value.Length + 16);
        for (var i = 0; i < value.Length; i++)
        {
            var ch = value[i];
            if (ch == '&')
            {
                var match = EntityRegex().Match(value, i);
                if (match.Success && match.Index == i)
                {
                    builder.Append(match.Value);
                    i += match.Length - 1;
                }
                else
                {
                    builder.Append("&amp;");
                }
            }
            else if (ch == '<')
            {
                builder.Append("&lt;");
            }
            else if (ch == '>')
            {
                builder.Append("&gt;");
            }
            else
            {
                builder.Append(ch);
            }
        }

        return builder.ToString();
    }

    private static string[] SplitLines(string markdown) =>
        markdown.Replace("\r\n", "\n", StringComparison.Ordinal)
            .Replace('\r', '\n')
            .Split('\n');

    private static bool TryFenceStart(string line, out (char Character, int Length, string Info) fence)
    {
        fence = default;
        var trimmed = line.TrimStart();
        if (trimmed.Length < 3 || trimmed[0] is not ('`' or '~'))
        {
            return false;
        }

        var ch = trimmed[0];
        var count = 0;
        while (count < trimmed.Length && trimmed[count] == ch)
        {
            count++;
        }

        if (count < 3)
        {
            return false;
        }

        var info = trimmed[count..].Trim();
        fence = (ch, count, info);
        return true;
    }

    private static bool IsFenceClose(string line, char ch, int minLength)
    {
        var trimmed = line.TrimStart();
        if (trimmed.Length < minLength)
        {
            return false;
        }

        var count = 0;
        while (count < trimmed.Length && trimmed[count] == ch)
        {
            count++;
        }

        return count >= minLength && trimmed[count..].Trim().Length == 0;
    }

    [GeneratedRegex(@"\[([^\]]*)\]\([^)]*\)")]
    private static partial Regex LinkRegex();

    [GeneratedRegex(@"&([A-Za-z][A-Za-z0-9]+|#\d+|#x[0-9A-Fa-f]+);")]
    private static partial Regex EntityRegex();

    private sealed class RenderState
    {
        private readonly Func<string, string>? _rewriteLink;
        private readonly Dictionary<string, int> _headingIds = new(StringComparer.Ordinal);

        public RenderState(Func<string, string>? rewriteLink)
        {
            _rewriteLink = rewriteLink;
        }

        public string RenderDocument(string markdown)
        {
            var lines = SplitLines(markdown);
            if (lines.Length > 0 && lines[0].Length > 0 && lines[0][0] == '\uFEFF')
            {
                lines[0] = lines[0][1..];
            }

            return RenderBlocks(lines);
        }

        private string RenderBlocks(string[] lines)
        {
            var output = new StringBuilder();
            var index = 0;
            while (index < lines.Length)
            {
                var line = lines[index];
                if (string.IsNullOrWhiteSpace(line))
                {
                    index++;
                    continue;
                }

                if (TryFenceStart(line, out var fence))
                {
                    var code = new List<string>();
                    var info = fence.Info;
                    index++;
                    while (index < lines.Length)
                    {
                        if (IsFenceClose(lines[index], fence.Character, fence.Length))
                        {
                            index++;
                            break;
                        }

                        code.Add(lines[index]);
                        index++;
                    }

                    output.Append(RenderCodeBlock(string.Join('\n', code), info));
                    continue;
                }

                if (TryHeading(line, out var level, out var headingText))
                {
                    var plainHeading = StripInlineMarkup(headingText);
                    var id = UniqueId(plainHeading);
                    output.Append($"<h{level} id=\"{EscapeHtml(id)}\"><span>{RenderInline(headingText)}</span><a class=\"heading-link\" href=\"#{EscapeHtml(id)}\" aria-label=\"Link to this section\">#</a></h{level}>\n");
                    index++;
                    continue;
                }

                if (index + 1 < lines.Length && line.Trim().Length > 0 && TrySetext(lines[index + 1], out var setextLevel))
                {
                    var plainHeading = StripInlineMarkup(line.Trim());
                    var id = UniqueId(plainHeading);
                    output.Append($"<h{setextLevel} id=\"{EscapeHtml(id)}\"><span>{RenderInline(line.Trim())}</span><a class=\"heading-link\" href=\"#{EscapeHtml(id)}\" aria-label=\"Link to this section\">#</a></h{setextLevel}>\n");
                    index += 2;
                    continue;
                }

                if (IsHorizontalRule(line))
                {
                    output.Append("<hr>\n");
                    index++;
                    continue;
                }

                if (TryTable(lines, index, out var tableHtml, out var tableNext))
                {
                    output.Append(tableHtml);
                    index = tableNext;
                    continue;
                }

                if (IsBlockquoteLine(line))
                {
                    var quoted = new List<string>();
                    while (index < lines.Length && (IsBlockquoteLine(lines[index]) || (string.IsNullOrWhiteSpace(lines[index]) && index + 1 < lines.Length && IsBlockquoteLine(lines[index + 1]))))
                    {
                        var q = lines[index].TrimStart();
                        if (q.StartsWith('>'))
                        {
                            q = q[1..];
                            if (q.StartsWith(' '))
                            {
                                q = q[1..];
                            }
                        }

                        quoted.Add(q);
                        index++;
                    }

                    output.Append("<blockquote>\n").Append(RenderBlocks(quoted.ToArray())).Append("</blockquote>\n");
                    continue;
                }

                if (TryListMarker(line, out var firstIndent, out var firstOrdered, out _))
                {
                    var listHtml = ParseList(lines, ref index, firstIndent, firstOrdered);
                    output.Append(listHtml);
                    continue;
                }

                // Paragraph: collect until blank or the start of another block.
                var paragraph = new List<string>();
                while (index < lines.Length && !string.IsNullOrWhiteSpace(lines[index]))
                {
                    if (paragraph.Count > 0 && IsBlockStart(lines, index))
                    {
                        break;
                    }

                    if (paragraph.Count > 0 && TryHeading(lines[index], out _, out _))
                    {
                        break;
                    }

                    paragraph.Add(lines[index].TrimStart());
                    index++;
                }

                if (paragraph.Count > 0)
                {
                    output.Append("<p>");
                    for (var p = 0; p < paragraph.Count; p++)
                    {
                        var current = paragraph[p];
                        var hardBreak = current.EndsWith("  ", StringComparison.Ordinal) || current.EndsWith('\\');
                        if (hardBreak)
                        {
                            current = current.TrimEnd();
                            if (current.EndsWith('\\'))
                            {
                                current = current[..^1];
                            }
                        }

                        output.Append(RenderInline(current));
                        if (p < paragraph.Count - 1)
                        {
                            output.Append(hardBreak ? "<br>\n" : "\n");
                        }
                    }

                    output.Append("</p>\n");
                }
            }

            return output.ToString();
        }

        private string RenderCodeBlock(string code, string info)
        {
            var language = info.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? string.Empty;
            var label = language.Length == 0 ? "text" : language;
            var languageClass = Regex.Replace(language, "[^A-Za-z0-9_-]", string.Empty);
            var builder = new StringBuilder();
            builder.Append("<div class=\"code-block\" data-lang=\"").Append(EscapeHtml(label)).Append("\">\n");
            builder.Append("  <div class=\"code-head\"><span class=\"code-lang\">").Append(EscapeHtml(label)).Append("</span>");
            builder.Append("<button class=\"code-copy\" type=\"button\" aria-label=\"Copy code\">Copy</button></div>\n");
            builder.Append("  <pre><code");
            if (languageClass.Length > 0)
            {
                builder.Append(" class=\"language-").Append(languageClass).Append('"');
            }

            builder.Append('>').Append(EscapeHtml(code)).Append("</code></pre>\n</div>\n");
            return builder.ToString();
        }

        private static bool TryHeading(string line, out int level, out string text)
        {
            level = 0;
            text = string.Empty;
            var trimmed = line.TrimStart();
            if (trimmed.Length == 0 || trimmed[0] != '#')
            {
                return false;
            }

            var count = 0;
            while (count < trimmed.Length && trimmed[count] == '#')
            {
                count++;
            }

            if (count is < 1 or > 6)
            {
                return false;
            }

            if (count < trimmed.Length && trimmed[count] != ' ' && trimmed[count] != '\t')
            {
                return false;
            }

            var heading = trimmed[count..].Trim();
            heading = Regex.Replace(heading, @"\s+#+\s*$", string.Empty).Trim();
            level = count;
            text = heading;
            return true;
        }

        private static bool TrySetext(string line, out int level)
        {
            level = 0;
            var trimmed = line.Trim();
            if (trimmed.Length == 0)
            {
                return false;
            }

            if (trimmed.All(c => c == '='))
            {
                level = 1;
                return true;
            }

            if (trimmed.All(c => c == '-'))
            {
                level = 2;
                return true;
            }

            return false;
        }

        private static bool IsHorizontalRule(string line)
        {
            var trimmed = line.Trim();
            if (trimmed.Length < 3)
            {
                return false;
            }

            var ch = trimmed[0];
            if (ch is not ('-' or '*' or '_'))
            {
                return false;
            }

            var count = 0;
            foreach (var c in trimmed)
            {
                if (c == ch)
                {
                    count++;
                }
                else if (c != ' ' && c != '\t')
                {
                    return false;
                }
            }

            return count >= 3;
        }

        private static bool IsBlockquoteLine(string line) => line.TrimStart().StartsWith('>');

        private bool IsBlockStart(string[] lines, int index)
        {
            var line = lines[index];
            if (TryFenceStart(line, out _) || IsHorizontalRule(line) || IsBlockquoteLine(line) || TryListMarker(line, out _, out _, out _))
            {
                return true;
            }

            if (TryHeading(line, out _, out _))
            {
                return true;
            }

            if (IsTableStart(lines, index))
            {
                return true;
            }

            if (index + 1 < lines.Length && TrySetext(lines[index + 1], out _))
            {
                return true;
            }

            return false;
        }

        private static bool TryListMarker(string line, out int indent, out bool ordered, out string content)
        {
            indent = 0;
            ordered = false;
            content = string.Empty;
            var i = 0;
            while (i < line.Length && line[i] == ' ')
            {
                i++;
            }

            if (i >= line.Length)
            {
                return false;
            }

            var markerStart = i;
            if (line[i] is '-' or '*' or '+')
            {
                i++;
                if (i >= line.Length || (line[i] != ' ' && line[i] != '\t'))
                {
                    return false;
                }
            }
            else if (char.IsDigit(line[i]))
            {
                while (i < line.Length && char.IsDigit(line[i]))
                {
                    i++;
                }

                if (i >= line.Length || (line[i] != '.' && line[i] != ')'))
                {
                    return false;
                }

                i++;
                if (i >= line.Length || (line[i] != ' ' && line[i] != '\t'))
                {
                    return false;
                }

                ordered = true;
            }
            else
            {
                return false;
            }

            indent = markerStart;
            content = line[i..].TrimStart();
            return true;
        }

        private string ParseList(string[] lines, ref int index, int baseIndent, bool ordered)
        {
            var items = new List<List<string>>();
            List<string>? current = null;

            while (index < lines.Length)
            {
                var line = lines[index];
                if (TryListMarker(line, out var indent, out var itemOrdered, out var content))
                {
                    if (itemOrdered != ordered || indent < baseIndent)
                    {
                        break;
                    }

                    if (indent == baseIndent)
                    {
                        current = [content];
                        items.Add(current);
                        index++;
                        continue;
                    }
                }

                if (string.IsNullOrWhiteSpace(line))
                {
                    // Include a blank line only when the list continues afterwards.
                    var lookahead = index + 1;
                    while (lookahead < lines.Length && string.IsNullOrWhiteSpace(lines[lookahead]))
                    {
                        lookahead++;
                    }

                    if (lookahead < lines.Length && TryListMarker(lines[lookahead], out var nextIndent, out var nextOrdered, out _)
                        && nextOrdered == ordered && nextIndent >= baseIndent)
                    {
                        if (current is not null)
                        {
                            current.Add(string.Empty);
                        }

                        index++;
                        continue;
                    }

                    break;
                }

                if (current is not null)
                {
                    var leading = 0;
                    while (leading < line.Length && line[leading] == ' ')
                    {
                        leading++;
                    }

                    if (leading > baseIndent)
                    {
                        var strip = Math.Min(line.Length, baseIndent + 2);
                        current.Add(line[strip..]);
                        index++;
                        continue;
                    }

                    // Lazy continuation line (plain text directly after an item).
                    if (!IsBlockStart(lines, index) && !line.TrimStart().StartsWith('#'))
                    {
                        current.Add(line.TrimStart());
                        index++;
                        continue;
                    }
                }

                break;
            }

            var builder = new StringBuilder();
            builder.Append(ordered ? "<ol>\n" : "<ul>\n");
            foreach (var item in items)
            {
                var rendered = RenderBlocks(item.ToArray());
                if (rendered.StartsWith("<p>", StringComparison.Ordinal) && rendered.EndsWith("</p>\n", StringComparison.Ordinal))
                {
                    var inner = rendered[3..^5];
                    if (!inner.Contains("<p>", StringComparison.Ordinal))
                    {
                        rendered = inner + "\n";
                    }
                }

                // Task list checkboxes.
                if (rendered.StartsWith("<p>[ ] ", StringComparison.Ordinal) || rendered.StartsWith("[ ] ", StringComparison.Ordinal))
                {
                    rendered = Regex.Replace(rendered, @"^(<p>)?\[ \] ", m => (m.Groups[1].Success ? m.Groups[1].Value : string.Empty) + "<span class=\"task-box\" aria-label=\"Incomplete\">☐</span> ");
                }
                else if (rendered.StartsWith("<p>[x] ", StringComparison.OrdinalIgnoreCase) || rendered.StartsWith("[x] ", StringComparison.OrdinalIgnoreCase))
                {
                    rendered = Regex.Replace(rendered, @"^(<p>)?\[[xX]\] ", m => (m.Groups[1].Success ? m.Groups[1].Value : string.Empty) + "<span class=\"task-box\" aria-label=\"Complete\">☑</span> ");
                }

                builder.Append("<li>").Append(rendered.TrimEnd('\n')).Append("</li>\n");
            }

            builder.Append(ordered ? "</ol>\n" : "</ul>\n");
            return builder.ToString();
        }

        private static bool IsTableStart(string[] lines, int index)
        {
            if (index + 1 >= lines.Length)
            {
                return false;
            }

            var header = lines[index];
            var separator = lines[index + 1];
            if (!header.Contains('|') || !separator.Contains('-'))
            {
                return false;
            }

            var cells = SplitTableCells(separator);
            if (cells.Count == 0)
            {
                return false;
            }

            return cells.All(cell => Regex.IsMatch(cell.Trim(), @"^:?-{3,}:?$"));
        }

        private bool TryTable(string[] lines, int index, out string html, out int next)
        {
            html = string.Empty;
            next = index;
            if (!IsTableStart(lines, index))
            {
                return false;
            }

            var header = ParseTableRow(lines[index]);
            var separator = ParseTableRow(lines[index + 1]);
            if (header.Count == 0 || separator.Count == 0)
            {
                return false;
            }

            var alignments = separator.Select(cell =>
            {
                var value = cell.Trim();
                var left = value.StartsWith(':');
                var right = value.EndsWith(':');
                return left && right ? "center" : right ? "right" : left ? "left" : null;
            }).ToArray();

            var count = Math.Max(header.Count, separator.Count);
            var builder = new StringBuilder();
            builder.Append("<div class=\"table-wrap\"><table><thead><tr>");
            for (var c = 0; c < count; c++)
            {
                var text = c < header.Count ? header[c].Trim() : string.Empty;
                var align = c < alignments.Length ? alignments[c] : null;
                builder.Append("<th");
                if (align is not null)
                {
                    builder.Append($" style=\"text-align:{align}\"");
                }

                builder.Append('>').Append(RenderInlineStatic(text)).Append("</th>");
            }

            builder.Append("</tr></thead><tbody>");
            var rowIndex = index + 2;
            while (rowIndex < lines.Length)
            {
                var line = lines[rowIndex];
                if (string.IsNullOrWhiteSpace(line) || !line.Contains('|'))
                {
                    break;
                }

                if (TryFenceStart(line, out _) || TryHeading(line, out _, out _))
                {
                    break;
                }

                var cells = ParseTableRow(line);
                builder.Append("<tr>");
                for (var c = 0; c < count; c++)
                {
                    var text = c < cells.Count ? cells[c].Trim() : string.Empty;
                    var align = c < alignments.Length ? alignments[c] : null;
                    builder.Append("<td");
                    if (align is not null)
                    {
                        builder.Append($" style=\"text-align:{align}\"");
                    }

                    builder.Append('>').Append(RenderInlineStatic(text)).Append("</td>");
                }

                builder.Append("</tr>");
                rowIndex++;
            }

            builder.Append("</tbody></table></div>\n");
            html = builder.ToString();
            next = rowIndex;
            return true;
        }

        private static List<string> SplitTableCells(string line)
        {
            var cells = new List<string>();
            var current = new StringBuilder();
            var trimmed = line.Trim();
            if (trimmed.StartsWith('|'))
            {
                trimmed = trimmed[1..];
            }

            if (trimmed.EndsWith('|') && !trimmed.EndsWith("\\|", StringComparison.Ordinal))
            {
                trimmed = trimmed[..^1];
            }

            var escaped = false;
            var tickRun = 0;
            var inCode = false;
            for (var i = 0; i < trimmed.Length; i++)
            {
                var ch = trimmed[i];
                if (escaped)
                {
                    current.Append(ch);
                    escaped = false;
                    continue;
                }

                if (ch == '\\')
                {
                    escaped = true;
                    current.Append(ch);
                    continue;
                }

                if (ch == '`')
                {
                    var run = 1;
                    while (i + run < trimmed.Length && trimmed[i + run] == '`')
                    {
                        run++;
                    }

                    if (!inCode)
                    {
                        inCode = true;
                        tickRun = run;
                    }
                    else if (run == tickRun)
                    {
                        inCode = false;
                    }

                    current.Append('`', run);
                    i += run - 1;
                    continue;
                }

                if (ch == '|' && !inCode)
                {
                    cells.Add(current.ToString());
                    current.Clear();
                    continue;
                }

                current.Append(ch);
            }

            cells.Add(current.ToString());
            return cells;
        }

        private static List<string> ParseTableRow(string line)
        {
            var cells = SplitTableCells(line);
            return cells.Select(cell => cell.Replace("\\|", "|", StringComparison.Ordinal)).ToList();
        }

        private string RenderInlineStatic(string text) => RenderInline(text);

        private string UniqueId(string plainText)
        {
            var baseId = Slugify(plainText);
            if (!_headingIds.TryGetValue(baseId, out var count))
            {
                _headingIds[baseId] = 1;
                return baseId;
            }

            count++;
            _headingIds[baseId] = count;
            return $"{baseId}-{count}";
        }

        private string RenderInline(string text)
        {
            if (string.IsNullOrEmpty(text))
            {
                return string.Empty;
            }

            var builder = new StringBuilder(text.Length + 16);
            var i = 0;
            while (i < text.Length)
            {
                var ch = text[i];
                if (ch == '\\' && i + 1 < text.Length && IsMarkdownPunctuation(text[i + 1]))
                {
                    builder.Append(EscapeHtml(text[i + 1].ToString()));
                    i += 2;
                    continue;
                }

                if (ch == '`')
                {
                    var run = 0;
                    while (i + run < text.Length && text[i + run] == '`')
                    {
                        run++;
                    }

                    var closing = FindBacktickRun(text, i + run, run);
                    if (closing >= 0)
                    {
                        var code = text[(i + run)..closing].Replace('\n', ' ');
                        if (code.Length >= 2 && code[0] == ' ' && code[^1] == ' ' && code.Trim().Length > 0)
                        {
                            code = code[1..^1];
                        }

                        builder.Append("<code>").Append(EscapeHtml(code)).Append("</code>");
                        i = closing + run;
                        continue;
                    }

                    builder.Append(EscapeHtml(new string('`', run)));
                    i += run;
                    continue;
                }

                if (ch == '!' && i + 1 < text.Length && text[i + 1] == '[')
                {
                    if (TryParseLink(text, i + 1, out var label, out var destination, out var title, out var end))
                    {
                        var url = RewriteUrl(destination);
                        builder.Append("<img src=\"").Append(EscapeHtml(url)).Append("\" alt=\"").Append(EscapeHtml(StripInlineMarkup(label))).Append('"');
                        if (!string.IsNullOrEmpty(title))
                        {
                            builder.Append(" title=\"").Append(EscapeHtml(title)).Append('"');
                        }

                        builder.Append(" loading=\"lazy\">");
                        i = end;
                        continue;
                    }
                }

                if (ch == '[')
                {
                    if (TryParseLink(text, i, out var label, out var destination, out var title, out var end))
                    {
                        var url = RewriteUrl(destination);
                        builder.Append("<a href=\"").Append(EscapeHtml(url)).Append('"');
                        if (!string.IsNullOrEmpty(title))
                        {
                            builder.Append(" title=\"").Append(EscapeHtml(title)).Append('"');
                        }

                        builder.Append('>').Append(RenderInline(label)).Append("</a>");
                        i = end;
                        continue;
                    }
                }

                if (ch == '<')
                {
                    var close = text.IndexOf('>', i + 1);
                    if (close > i)
                    {
                        var inside = text[(i + 1)..close];
                        if (inside.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || inside.StartsWith("https://", StringComparison.OrdinalIgnoreCase) || inside.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase))
                        {
                            builder.Append("<a href=\"").Append(EscapeHtml(inside)).Append("\">").Append(EscapeHtml(inside)).Append("</a>");
                            i = close + 1;
                            continue;
                        }
                    }
                }

                if ((ch == '*' || ch == '_' || ch == '~') && i + 1 < text.Length && text[i + 1] == ch)
                {
                    var marker = new string(ch, 2);
                    if (ch == '~' || marker is "**" or "__")
                    {
                        var closing = FindClosingMarker(text, i + 2, marker);
                        if (closing > i + 2)
                        {
                            var inner = text[(i + 2)..closing];
                            if (ch == '~')
                            {
                                builder.Append("<del>").Append(RenderInline(inner)).Append("</del>");
                            }
                            else
                            {
                                builder.Append("<strong>").Append(RenderInline(inner)).Append("</strong>");
                            }

                            i = closing + 2;
                            continue;
                        }
                    }
                }

                if ((ch == '*' || ch == '_') && i + 1 < text.Length && text[i + 1] != ch && text[i + 1] != ' ')
                {
                    var closing = FindClosingSingle(text, i + 1, ch);
                    if (closing > i + 1)
                    {
                        builder.Append("<em>").Append(RenderInline(text[(i + 1)..closing])).Append("</em>");
                        i = closing + 1;
                        continue;
                    }
                }

                // Plain text run up to the next special character.
                var start = i;
                i++;
                while (i < text.Length && !IsInlineSpecial(text[i]))
                {
                    i++;
                }

                builder.Append(EscapeTextPreservingEntities(text[start..i]));
            }

            return builder.ToString();
        }

        private string RewriteUrl(string url)
        {
            if (_rewriteLink is null)
            {
                return url;
            }

            return _rewriteLink(url);
        }

        private static bool IsInlineSpecial(char ch) => ch is '\\' or '`' or '[' or '!' or '<' or '*' or '_' or '~';

        private static bool IsMarkdownPunctuation(char ch) => "\\`*_{}[]()#+-.!>~|".Contains(ch);

        private static int FindBacktickRun(string text, int start, int run)
        {
            var i = start;
            while (i < text.Length)
            {
                if (text[i] == '`')
                {
                    var count = 0;
                    while (i + count < text.Length && text[i + count] == '`')
                    {
                        count++;
                    }

                    if (count == run)
                    {
                        return i;
                    }

                    i += count;
                    continue;
                }

                i++;
            }

            return -1;
        }

        private static int FindClosingMarker(string text, int start, string marker)
        {
            var index = start;
            while (index < text.Length - 1)
            {
                var found = text.IndexOf(marker, index, StringComparison.Ordinal);
                if (found < 0)
                {
                    return -1;
                }

                if (found > start && text[found - 1] != '\\')
                {
                    return found;
                }

                index = found + marker.Length;
            }

            return -1;
        }

        private static int FindClosingSingle(string text, int start, char marker)
        {
            var i = start;
            while (i < text.Length)
            {
                if (text[i] == '\\')
                {
                    i += 2;
                    continue;
                }

                if (text[i] == marker)
                {
                    if (marker == '_' && i + 1 < text.Length && char.IsLetterOrDigit(text[i + 1]))
                    {
                        i++;
                        continue;
                    }

                    if (i > start && text[i - 1] != ' ')
                    {
                        return i;
                    }
                }

                i++;
            }

            return -1;
        }

        private static bool TryParseLink(string text, int openBracket, out string label, out string destination, out string title, out int end)
        {
            label = string.Empty;
            destination = string.Empty;
            title = string.Empty;
            end = openBracket;
            if (openBracket >= text.Length || text[openBracket] != '[')
            {
                return false;
            }

            var depth = 0;
            var closeBracket = -1;
            for (var i = openBracket; i < text.Length; i++)
            {
                if (text[i] == '\\')
                {
                    i++;
                    continue;
                }

                if (text[i] == '[')
                {
                    depth++;
                }
                else if (text[i] == ']')
                {
                    depth--;
                    if (depth == 0)
                    {
                        closeBracket = i;
                        break;
                    }
                }
            }

            if (closeBracket < 0 || closeBracket + 1 >= text.Length || text[closeBracket + 1] != '(')
            {
                return false;
            }

            label = text[(openBracket + 1)..closeBracket];
            var i2 = closeBracket + 2;
            while (i2 < text.Length && char.IsWhiteSpace(text[i2]))
            {
                i2++;
            }

            if (i2 < text.Length && text[i2] == '<')
            {
                var closeAngle = text.IndexOf('>', i2 + 1);
                if (closeAngle < 0)
                {
                    return false;
                }

                destination = text[(i2 + 1)..closeAngle];
                i2 = closeAngle + 1;
            }
            else
            {
                var destStart = i2;
                var parenDepth = 0;
                while (i2 < text.Length)
                {
                    var c = text[i2];
                    if (c == '\\' && i2 + 1 < text.Length)
                    {
                        i2 += 2;
                        continue;
                    }

                    if (c == '(')
                    {
                        parenDepth++;
                    }
                    else if (c == ')')
                    {
                        if (parenDepth == 0)
                        {
                            break;
                        }

                        parenDepth--;
                    }
                    else if (char.IsWhiteSpace(c) && parenDepth == 0)
                    {
                        break;
                    }

                    i2++;
                }

                destination = text[destStart..i2];
            }

            while (i2 < text.Length && char.IsWhiteSpace(text[i2]))
            {
                i2++;
            }

            if (i2 < text.Length && (text[i2] == '"' || text[i2] == '\''))
            {
                var quote = text[i2];
                var titleStart = i2 + 1;
                var titleEnd = text.IndexOf(quote, titleStart);
                if (titleEnd < 0)
                {
                    return false;
                }

                title = text[titleStart..titleEnd];
                i2 = titleEnd + 1;
                while (i2 < text.Length && char.IsWhiteSpace(text[i2]))
                {
                    i2++;
                }
            }

            if (i2 >= text.Length || text[i2] != ')')
            {
                return false;
            }

            end = i2 + 1;
            return true;
        }
    }
}
