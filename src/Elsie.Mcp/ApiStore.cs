using System.Text;

namespace Elsie.Mcp;

internal sealed class ApiStore
{
    private readonly List<ApiTypeData> _types;
    private readonly List<ApiTypeData> _typesByFullName;
    private readonly Dictionary<string, List<ApiTypeData>> _byName;

    public ApiStore(ApiData data)
    {
        _types = data.Types
            .OrderBy(type => type.FullName, StringComparer.Ordinal)
            .ToList();
        _typesByFullName = _types;
        _byName = new Dictionary<string, List<ApiTypeData>>(StringComparer.OrdinalIgnoreCase);
        foreach (var type in _types)
        {
            AddName(type.FullName, type);
            AddName(type.DisplayName, type);
            AddName(type.Name, type);
            AddName(StripGenericSuffix(type.Name), type);
        }
    }

    private void AddName(string name, ApiTypeData type)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return;
        }

        if (!_byName.TryGetValue(name, out var list))
        {
            list = [];
            _byName[name] = list;
        }

        if (!list.Contains(type))
        {
            list.Add(type);
        }
    }

    public string Search(string query)
    {
        var queryLower = query.Trim().ToLowerInvariant();
        var terms = queryLower.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
            .Select(term => term.Trim('"', '\'', '.', ',', '?', '!'))
            .Where(term => term.Length > 0)
            .Distinct(StringComparer.Ordinal)
            .ToList();
        if (terms.Count == 0)
        {
            throw new ToolExecutionException("Query must contain at least one search term.");
        }

        var results = new List<(ApiTypeData Type, double Score, List<(ApiMemberData Member, double Score)> Members)>();
        foreach (var type in _types)
        {
            var typeScore = ScoreType(type, queryLower, terms);
            var memberScores = new List<(ApiMemberData Member, double Score)>();
            foreach (var member in type.Members)
            {
                var score = ScoreMember(member, queryLower, terms);
                if (score > 0)
                {
                    memberScores.Add((member, score));
                }
            }

            if (typeScore <= 0 && memberScores.Count == 0)
            {
                continue;
            }

            if (typeScore <= 0)
            {
                typeScore = 1;
            }

            if (memberScores.Count > 0)
            {
                typeScore += Math.Min(30, memberScores.Max(item => item.Score) * 0.2);
            }

            memberScores.Sort((a, b) =>
            {
                var compare = b.Score.CompareTo(a.Score);
                return compare != 0 ? compare : StringComparer.Ordinal.Compare(a.Member.Signature, b.Member.Signature);
            });
            results.Add((type, typeScore, memberScores));
        }

        if (results.Count == 0)
        {
            return $"No Elsie API types or members matched \"{query.Trim()}\". Try a type name such as ElsieApp, ElsieModule, or ElsieResults, or a member such as MapGet or Json.";
        }

        const int maxTypes = 12;
        const int maxMembers = 6;
        var builder = new StringBuilder();
        builder.Append("API search results for \"").Append(query.Trim()).Append("\":\n\n");
        foreach (var result in results
                     .OrderByDescending(item => item.Score)
                     .ThenBy(item => item.Type.FullName, StringComparer.Ordinal)
                     .Take(maxTypes))
        {
            builder.Append("### ").Append(result.Type.FullName).Append(" (").Append(result.Type.Kind).Append(")\n");
            builder.Append("- Namespace: `").Append(result.Type.Namespace).Append("`\n");
            builder.Append("- Signature: `").Append(result.Type.Signature).Append("`\n");
            builder.Append("- Summary: ").Append(string.IsNullOrWhiteSpace(result.Type.Summary) ? "(no XML documentation summary)" : result.Type.Summary).Append('\n');
            if (result.Members.Count > 0)
            {
                builder.Append("- Matching members:\n");
                foreach (var member in result.Members.Take(maxMembers))
                {
                    builder.Append("  - `").Append(member.Member.Signature).Append("`");
                    if (!string.IsNullOrWhiteSpace(member.Member.Summary))
                    {
                        builder.Append(" — ").Append(member.Member.Summary);
                    }

                    builder.Append('\n');
                }
            }

            builder.Append('\n');
        }

        builder.Append("Use elsie_get_api with a full type name to read members, parameters, and remarks.");
        return builder.ToString();
    }

    public string GetApi(string typeName)
    {
        var normalized = NormalizeTypeName(typeName);
        if (normalized.Length == 0)
        {
            throw new ToolExecutionException("Type name must not be empty.");
        }

        var exact = _types.FirstOrDefault(type => string.Equals(type.FullName, normalized, StringComparison.OrdinalIgnoreCase));
        if (exact is not null)
        {
            return FormatType(exact);
        }

        if (_byName.TryGetValue(normalized + "Attribute", out var attributeMatches) && attributeMatches.Count == 1)
        {
            return FormatType(attributeMatches[0]);
        }

        if (_byName.TryGetValue(normalized, out var matches))
        {
            if (matches.Count == 1)
            {
                return FormatType(matches[0]);
            }

            var candidates = string.Join(", ", matches.Take(10).Select(type => type.FullName));
            throw new ToolExecutionException($"Type name '{typeName.Trim()}' is ambiguous. Use a full type name: {candidates}.");
        }

        var partial = _types
            .Where(type => type.FullName.Contains(normalized, StringComparison.OrdinalIgnoreCase)
                || type.Name.Contains(normalized, StringComparison.OrdinalIgnoreCase))
            .OrderBy(type => type.FullName, StringComparer.Ordinal)
            .Take(10)
            .Select(type => type.FullName)
            .ToList();
        var hint = partial.Count > 0 ? " Did you mean: " + string.Join(", ", partial) + "?" : string.Empty;
        throw new ToolExecutionException($"Elsie API type '{typeName.Trim()}' was not found.{hint}");
    }

    private static string FormatType(ApiTypeData type)
    {
        var builder = new StringBuilder();
        builder.Append("# ").Append(type.FullName).Append('\n');
        builder.Append("**Kind:** ").Append(type.Kind).Append("  \n");
        builder.Append("**Namespace:** `").Append(string.IsNullOrEmpty(type.Namespace) ? "global" : type.Namespace).Append("`  \n");
        builder.Append("**Assembly:** `").Append(type.AssemblyName).Append("`\n\n");
        builder.Append("```csharp\n").Append(type.Signature).Append("\n```\n\n");
        if (!string.IsNullOrWhiteSpace(type.Summary))
        {
            builder.Append("**Summary:** ").Append(type.Summary).Append("\n\n");
        }

        if (!string.IsNullOrWhiteSpace(type.Remarks))
        {
            builder.Append("## Remarks\n\n").Append(type.Remarks).Append("\n\n");
        }

        if (type.TypeParameters.Count > 0)
        {
            builder.Append("## Type parameters\n\n");
            foreach (var parameter in type.TypeParameters)
            {
                builder.Append("- `").Append(parameter.Name).Append('`');
                if (!string.IsNullOrWhiteSpace(parameter.Description))
                {
                    builder.Append(" — ").Append(parameter.Description);
                }

                builder.Append('\n');
            }

            builder.Append('\n');
        }

        builder.Append("## Members\n\n");
        if (type.Members.Count == 0)
        {
            builder.Append("(No public members.)\n");
            return builder.ToString().TrimEnd('\n') + "\n";
        }

        foreach (var group in type.Members.GroupBy(member => GroupName(type, member.Kind)))
        {
            builder.Append("### ").Append(group.Key).Append("\n\n");
            foreach (var member in group)
            {
                builder.Append("#### `").Append(member.Signature).Append("`\n\n");
                if (!string.IsNullOrWhiteSpace(member.Summary))
                {
                    builder.Append(member.Summary).Append("\n\n");
                }

                if (member.Parameters.Count > 0)
                {
                    builder.Append("Parameters:\n");
                    foreach (var parameter in member.Parameters)
                    {
                        builder.Append("- `").Append(parameter.Name).Append("` (`").Append(parameter.Type).Append('`');
                        if (parameter.Optional)
                        {
                            builder.Append(", optional");
                        }

                        builder.Append(')');
                        if (!string.IsNullOrWhiteSpace(parameter.Description))
                        {
                            builder.Append(": ").Append(parameter.Description);
                        }

                        builder.Append('\n');
                    }

                    builder.Append('\n');
                }

                if (!string.IsNullOrWhiteSpace(member.Returns))
                {
                    builder.Append("Returns: ").Append(member.Returns).Append("\n\n");
                }

                if (member.Exceptions.Count > 0)
                {
                    builder.Append("Exceptions:\n");
                    foreach (var exception in member.Exceptions)
                    {
                        builder.Append("- `").Append(exception.Type).Append('`');
                        if (!string.IsNullOrWhiteSpace(exception.Description))
                        {
                            builder.Append(": ").Append(exception.Description);
                        }

                        builder.Append('\n');
                    }

                    builder.Append('\n');
                }

                if (!string.IsNullOrWhiteSpace(member.Remarks))
                {
                    builder.Append("Remarks: ").Append(member.Remarks).Append("\n\n");
                }
            }
        }

        return builder.ToString().TrimEnd('\n') + "\n";
    }

    private static string GroupName(ApiTypeData type, string kind) =>
        kind.ToLowerInvariant() switch
        {
            "constructor" => "Constructors",
            "field" => type.Kind == "enum" ? "Values" : "Fields",
            "property" => "Properties",
            "method" => "Methods",
            "event" => "Events",
            _ => "Members",
        };

    private static double ScoreType(ApiTypeData type, string query, IReadOnlyList<string> terms)
    {
        var name = type.Name.ToLowerInvariant();
        var fullName = type.FullName.ToLowerInvariant();
        var summary = type.Summary.ToLowerInvariant();
        var ns = type.Namespace.ToLowerInvariant();
        double score = 0;

        if (name == query)
        {
            score += 120;
        }
        else if (name.StartsWith(query, StringComparison.Ordinal))
        {
            score += 80;
        }
        else if (name.Contains(query, StringComparison.Ordinal))
        {
            score += 60;
        }

        if (fullName.Contains(query, StringComparison.Ordinal))
        {
            score += 40;
        }

        if (summary.Contains(query, StringComparison.Ordinal))
        {
            score += 18;
        }

        var matched = 0;
        foreach (var term in terms)
        {
            var termScore = 0;
            if (name.Contains(term, StringComparison.Ordinal))
            {
                termScore += 35;
            }

            if (fullName.Contains(term, StringComparison.Ordinal))
            {
                termScore += 20;
            }

            if (ns.Contains(term, StringComparison.Ordinal))
            {
                termScore += 8;
            }

            if (summary.Contains(term, StringComparison.Ordinal))
            {
                termScore += 6;
            }

            if (termScore > 0)
            {
                matched++;
            }

            score += termScore;
        }

        if (matched == terms.Count)
        {
            score += 50;
        }

        return score;
    }

    private static double ScoreMember(ApiMemberData member, string query, IReadOnlyList<string> terms)
    {
        var name = member.Name.ToLowerInvariant();
        var signature = member.Signature.ToLowerInvariant();
        var summary = member.Summary.ToLowerInvariant();
        double score = 0;

        if (name == query)
        {
            score += 85;
        }
        else if (name.StartsWith(query, StringComparison.Ordinal))
        {
            score += 60;
        }
        else if (name.Contains(query, StringComparison.Ordinal))
        {
            score += 42;
        }

        if (signature.Contains(query, StringComparison.Ordinal))
        {
            score += 22;
        }

        if (summary.Contains(query, StringComparison.Ordinal))
        {
            score += 12;
        }

        var matched = 0;
        foreach (var term in terms)
        {
            var termScore = 0;
            if (name.Contains(term, StringComparison.Ordinal))
            {
                termScore += 30;
            }

            if (signature.Contains(term, StringComparison.Ordinal))
            {
                termScore += 12;
            }

            if (summary.Contains(term, StringComparison.Ordinal))
            {
                termScore += 5;
            }

            if (termScore > 0)
            {
                matched++;
            }

            score += termScore;
        }

        if (matched == terms.Count)
        {
            score += 25;
        }

        return score;
    }

    private static string NormalizeTypeName(string typeName)
    {
        var value = typeName.Trim();
        if (value.StartsWith("global::", StringComparison.Ordinal))
        {
            value = value["global::".Length..];
        }

        var generic = value.IndexOf('<', StringComparison.Ordinal);
        if (generic >= 0)
        {
            value = value[..generic];
        }

        return value.Replace('+', '.').Trim();
    }

    private static string StripGenericSuffix(string name)
    {
        var tick = name.IndexOf('`', StringComparison.Ordinal);
        return tick >= 0 ? name[..tick] : name;
    }
}
