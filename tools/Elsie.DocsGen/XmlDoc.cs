using System.Xml.Linq;

namespace Elsie.DocsGen;

/// <summary>One XML documentation comment from a compiler-generated XML documentation file.</summary>
public sealed class XmlDocComment
{
    public XElement? Summary { get; init; }
    public XElement? Remarks { get; init; }
    public XElement? Returns { get; init; }
    public IReadOnlyDictionary<string, XElement> Params { get; init; } = new Dictionary<string, XElement>();
    public IReadOnlyDictionary<string, XElement> TypeParams { get; init; } = new Dictionary<string, XElement>();
    public IReadOnlyList<(string? Cref, XElement Content)> Exceptions { get; init; } = [];
    public IReadOnlyList<XElement> SeeAlso { get; init; } = [];

    /// <summary>Plain text summary used for search results and metadata descriptions.</summary>
    public string PlainTextSummary => Summary is null ? string.Empty : XmlDocSet.Flatten(Summary).Trim();

    public bool InheritDoc { get; init; }
    public string? InheritDocCref { get; init; }
    public bool HasSummary => !string.IsNullOrWhiteSpace(PlainTextSummary);
}

/// <summary>Loaded XML documentation members keyed by compiler member ID.</summary>
public sealed class XmlDocSet
{
    private readonly Dictionary<string, XmlDocComment> _members;

    private XmlDocSet(Dictionary<string, XmlDocComment> members) => _members = members;

    public int Count => _members.Count;

    public IReadOnlyDictionary<string, XmlDocComment> Members => _members;

    public static XmlDocSet Empty { get; } = new(new Dictionary<string, XmlDocComment>(StringComparer.Ordinal));

    public bool TryGet(string id, out XmlDocComment comment) => _members.TryGetValue(id, out comment!);

    public XmlDocComment? Get(string id) => _members.TryGetValue(id, out var comment) ? comment : null;

    public static XmlDocSet Load(string? xmlPath)
    {
        if (string.IsNullOrEmpty(xmlPath) || !File.Exists(xmlPath))
        {
            return Empty;
        }

        var document = XDocument.Load(xmlPath, LoadOptions.PreserveWhitespace);
        var members = new Dictionary<string, XmlDocComment>(StringComparer.Ordinal);
        var root = document.Root;
        if (root is null)
        {
            return Empty;
        }

        foreach (var member in root.Descendants("member"))
        {
            var name = member.Attribute("name")?.Value;
            if (string.IsNullOrEmpty(name))
            {
                continue;
            }

            var parameters = new Dictionary<string, XElement>(StringComparer.Ordinal);
            foreach (var parameter in member.Elements("param"))
            {
                var parameterName = parameter.Attribute("name")?.Value;
                if (!string.IsNullOrEmpty(parameterName))
                {
                    parameters[parameterName] = parameter;
                }
            }

            var typeParameters = new Dictionary<string, XElement>(StringComparer.Ordinal);
            foreach (var typeParameter in member.Elements("typeparam"))
            {
                var parameterName = typeParameter.Attribute("name")?.Value;
                if (!string.IsNullOrEmpty(parameterName))
                {
                    typeParameters[parameterName] = typeParameter;
                }
            }

            var exceptions = new List<(string? Cref, XElement Content)>();
            foreach (var exception in member.Elements("exception"))
            {
                exceptions.Add((exception.Attribute("cref")?.Value, exception));
            }

            members[name] = new XmlDocComment
            {
                Summary = member.Element("summary"),
                Remarks = member.Element("remarks"),
                Returns = member.Element("returns"),
                Params = parameters,
                TypeParams = typeParameters,
                Exceptions = exceptions,
                SeeAlso = [.. member.Elements("seealso")],
                InheritDoc = member.Element("inheritdoc") is not null,
                InheritDocCref = member.Element("inheritdoc")?.Attribute("cref")?.Value,
            };
        }

        return new XmlDocSet(members);
    }

    public static XmlDocSet Merge(IEnumerable<XmlDocSet> sets)
    {
        var members = new Dictionary<string, XmlDocComment>(StringComparer.Ordinal);
        foreach (var set in sets)
        {
            foreach (var pair in set._members)
            {
                members.TryAdd(pair.Key, pair.Value);
            }
        }

        return new XmlDocSet(members);
    }

    /// <summary>Flattens an XML documentation element to plain text.</summary>
    public static string Flatten(XElement element)
    {
        var builder = new System.Text.StringBuilder();
        AppendPlain(element, builder);
        return builder.ToString();
    }

    private static void AppendPlain(XNode node, System.Text.StringBuilder builder)
    {
        switch (node)
        {
            case XText text:
                builder.Append(text.Value);
                break;
            case XElement element:
                switch (element.Name.LocalName)
                {
                    case "see":
                    case "seealso":
                        var cref = element.Attribute("cref")?.Value;
                        if (!string.IsNullOrEmpty(cref))
                        {
                            builder.Append(FriendlyCref(cref));
                        }
                        else
                        {
                            foreach (var child in element.Nodes())
                            {
                                AppendPlain(child, builder);
                            }
                        }
                        break;
                    case "paramref":
                    case "typeparamref":
                        builder.Append(element.Attribute("name")?.Value);
                        break;
                    default:
                        foreach (var child in element.Nodes())
                        {
                            AppendPlain(child, builder);
                        }
                        break;
                }
                break;
        }
    }

    public static string FriendlyCref(string cref)
    {
        var value = cref;
        if (value.Length > 2 && value[1] == ':')
        {
            value = value[2..];
        }

        var paren = value.IndexOf('(');
        if (paren >= 0)
        {
            value = value[..paren];
        }

        value = value.Replace('`', ' ').Trim();
        return value;
    }
}
