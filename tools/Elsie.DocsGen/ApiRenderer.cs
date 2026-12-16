using System.Globalization;
using System.Reflection;
using System.Text;
using System.Xml.Linq;

namespace Elsie.DocsGen;

/// <summary>Renders generated API reference pages as static HTML.</summary>
public static class ApiRenderer
{
    public static string RenderTypePage(ApiModel model, ApiType apiType, string currentPagePath)
    {
        var type = apiType.Type;
        var builder = new StringBuilder();
        var nsPage = LinkRewriter.RelativeUrl(currentPagePath, ApiPaths.NamespacePage(apiType.Namespace));
        var apiIndex = LinkRewriter.RelativeUrl(currentPagePath, "api/index.html");

        builder.Append("<nav class=\"breadcrumb\" aria-label=\"Breadcrumb\">");
        builder.Append("<a href=\"").Append(Escape(apiIndex)).Append("\">API</a>");
        builder.Append("<span aria-hidden=\"true\">/</span>");
        builder.Append("<a href=\"").Append(Escape(nsPage)).Append("\">").Append(Escape(string.IsNullOrEmpty(apiType.Namespace) ? "global" : apiType.Namespace)).Append("</a>");
        builder.Append("<span aria-hidden=\"true\">/</span><span aria-current=\"page\">").Append(Escape(apiType.Name)).Append("</span>");
        builder.Append("</nav>\n");

        builder.Append("<header class=\"page-head api-head\">\n");
        builder.Append("<p class=\"eyebrow\">").Append(Escape(apiType.Kind)).Append(" · ").Append(Escape(apiType.AssemblyName)).Append("</p>\n");
        builder.Append("<h1>").Append(Escape(apiType.DisplayName)).Append("</h1>\n");
        if (!string.IsNullOrEmpty(apiType.Namespace))
        {
            var nsHref = LinkRewriter.RelativeUrl(currentPagePath, ApiPaths.NamespacePage(apiType.Namespace));
            builder.Append("<p class=\"api-namespace\">Namespace: <a href=\"").Append(Escape(nsHref)).Append("\">").Append(Escape(apiType.Namespace)).Append("</a></p>\n");
        }

        builder.Append("</header>\n");

        builder.Append("<div class=\"doc-summary\">");
        builder.Append(RenderDocBlock(model, apiType.Doc?.Summary, currentPagePath, "This type has no XML documentation summary."));
        builder.Append("</div>\n");

        builder.Append("<div class=\"api-declaration\"><pre><code>");
        builder.Append(RenderTypeDeclaration(model, apiType, currentPagePath));
        builder.Append("</code></pre></div>\n");

        if (apiType.TypeParameters.Count > 0)
        {
            builder.Append("<section class=\"api-section\" id=\"type-parameters\"><h2>Type parameters</h2><dl class=\"params\">");
            foreach (var parameter in apiType.TypeParameters)
            {
                builder.Append("<dt><code>").Append(Escape(parameter.Name)).Append("</code></dt><dd>");
                if (apiType.Doc?.TypeParams.TryGetValue(parameter.Name, out var typeParamDoc) == true)
                {
                    builder.Append(RenderInlineNodes(model, typeParamDoc, currentPagePath));
                }

                builder.Append("</dd>");
            }

            builder.Append("</dl></section>\n");
        }

        builder.Append(RenderRelatedTypes(model, apiType, currentPagePath));
        builder.Append(RenderSeeAlso(model, apiType.Doc, currentPagePath));

        var grouped = apiType.Members.GroupBy(member => member.Kind).ToDictionary(group => group.Key, group => group.ToList());
        if (apiType.IsEnum)
        {
            RenderMemberGroup(builder, model, apiType, "Values", grouped.GetValueOrDefault(ApiMemberKind.Field), currentPagePath);
        }
        else
        {
            RenderMemberGroup(builder, model, apiType, "Constructors", grouped.GetValueOrDefault(ApiMemberKind.Constructor), currentPagePath);
            RenderMemberGroup(builder, model, apiType, "Fields", grouped.GetValueOrDefault(ApiMemberKind.Field), currentPagePath);
            RenderMemberGroup(builder, model, apiType, "Properties", grouped.GetValueOrDefault(ApiMemberKind.Property), currentPagePath);
            RenderMemberGroup(builder, model, apiType, "Methods", grouped.GetValueOrDefault(ApiMemberKind.Method), currentPagePath);
            RenderMemberGroup(builder, model, apiType, "Events", grouped.GetValueOrDefault(ApiMemberKind.Event), currentPagePath);
        }

        return builder.ToString();
    }

    public static string RenderNamespacePage(ApiModel model, ApiNamespace apiNamespace, string currentPagePath)
    {
        var builder = new StringBuilder();
        var apiIndex = LinkRewriter.RelativeUrl(currentPagePath, "api/index.html");
        builder.Append("<nav class=\"breadcrumb\" aria-label=\"Breadcrumb\"><a href=\"").Append(Escape(apiIndex)).Append("\">API</a><span aria-hidden=\"true\">/</span><span aria-current=\"page\">").Append(Escape(string.IsNullOrEmpty(apiNamespace.Name) ? "global" : apiNamespace.Name)).Append("</span></nav>\n");
        builder.Append("<header class=\"page-head\"><p class=\"eyebrow\">Namespace</p><h1>").Append(Escape(string.IsNullOrEmpty(apiNamespace.Name) ? "global" : apiNamespace.Name)).Append("</h1>");
        builder.Append("<p class=\"lede\">").Append(apiNamespace.Types.Count).Append(apiNamespace.Types.Count == 1 ? " public type." : " public types.").Append("</p></header>\n");
        builder.Append("<ul class=\"type-list\">\n");
        foreach (var type in apiNamespace.Types)
        {
            var href = LinkRewriter.RelativeUrl(currentPagePath, type.PagePath);
            builder.Append("<li><div class=\"type-list-head\"><a href=\"").Append(Escape(href)).Append("\"><code>").Append(Escape(type.DisplayName)).Append("</code></a> <span class=\"kind-badge\">").Append(Escape(type.Kind)).Append("</span></div>");
            var summary = type.Doc?.Summary;
            if (summary is not null)
            {
                builder.Append("<p>").Append(RenderInlineNodes(model, summary, currentPagePath, plain: true)).Append("</p>");
            }

            builder.Append("</li>\n");
        }

        builder.Append("</ul>\n");
        return builder.ToString();
    }

    public static string RenderTypeIndexList(ApiModel model, string currentPagePath)
    {
        var builder = new StringBuilder();
        foreach (var apiNamespace in model.Namespaces)
        {
            var nsHref = LinkRewriter.RelativeUrl(currentPagePath, apiNamespace.PagePath);
            builder.Append("<section class=\"type-index-group\"><h2><a href=\"").Append(Escape(nsHref)).Append("\">").Append(Escape(string.IsNullOrEmpty(apiNamespace.Name) ? "global" : apiNamespace.Name)).Append("</a> <span class=\"count\">").Append(apiNamespace.Types.Count).Append("</span></h2><ul class=\"type-list\">");
            foreach (var type in apiNamespace.Types)
            {
                var href = LinkRewriter.RelativeUrl(currentPagePath, type.PagePath);
                builder.Append("<li data-type-search-item data-name=\"").Append(Escape(type.DisplayName.ToLowerInvariant())).Append("\" data-fullname=\"").Append(Escape(type.FullName.ToLowerInvariant())).Append("\" data-namespace=\"").Append(Escape(type.Namespace.ToLowerInvariant())).Append("\">");
                builder.Append("<div class=\"type-list-head\"><a href=\"").Append(Escape(href)).Append("\"><code>").Append(Escape(type.DisplayName)).Append("</code></a> <span class=\"kind-badge\">").Append(Escape(type.Kind)).Append("</span></div>");
                builder.Append("<p>").Append(Escape(type.Doc?.PlainTextSummary ?? string.Empty)).Append("</p></li>");
            }

            builder.Append("</ul></section>\n");
        }

        return builder.ToString();
    }

    public static string RenderTypeReference(ApiModel model, Type type, string currentPagePath)
    {
        if (type.IsByRef)
        {
            return RenderTypeReference(model, type.GetElementType()!, currentPagePath);
        }

        if (type.IsPointer)
        {
            return RenderTypeReference(model, type.GetElementType()!, currentPagePath) + "*";
        }

        if (type.IsArray)
        {
            var rank = type.GetArrayRank();
            return RenderTypeReference(model, type.GetElementType()!, currentPagePath) + (rank == 1 ? "[]" : "[" + new string(',', rank - 1) + "]");
        }

        if (type.IsGenericParameter)
        {
            return "<span class=\"type-param\">" + Escape(type.Name) + "</span>";
        }

        if (type.IsGenericType)
        {
            var definition = type.GetGenericTypeDefinition();
            if (definition == typeof(Nullable<>))
            {
                return RenderTypeReference(model, type.GetGenericArguments()[0], currentPagePath) + "?";
            }

            var arguments = type.GetGenericArguments();
            var builder = new StringBuilder(RenderSimpleTypeReference(model, definition, currentPagePath));
            builder.Append("&lt;");
            for (var i = 0; i < arguments.Length; i++)
            {
                if (i > 0)
                {
                    builder.Append(", ");
                }

                builder.Append(RenderTypeReference(model, arguments[i], currentPagePath));
            }

            builder.Append("&gt;");
            return builder.ToString();
        }

        return RenderSimpleTypeReference(model, type, currentPagePath);
    }

    private static string RenderSimpleTypeReference(ApiModel model, Type type, string currentPagePath)
    {
        var display = DisplayTypeName(type);
        if (type == typeof(void))
        {
            return "<span class=\"type-keyword\">void</span>";
        }

        var apiType = model.FindType(type);
        if (apiType is not null)
        {
            var href = LinkRewriter.RelativeUrl(currentPagePath, apiType.PagePath);
            return $"<a class=\"type-link\" href=\"{Escape(href)}\"><code>{Escape(display)}</code></a>";
        }

        if (ApiModel.IsMicrosoftType(type))
        {
            var url = ApiModel.LearnUrl(type);
            var keyword = TryKeyword(type);
            var label = keyword ?? display;
            return $"<a class=\"type-link external\" href=\"{Escape(url)}\"><code>{Escape(label)}</code></a>";
        }

        return $"<code class=\"type-name\">{Escape(display)}</code>";
    }

    public static string RenderCref(ApiModel model, string cref, string currentPagePath)
    {
        if (string.IsNullOrWhiteSpace(cref))
        {
            return string.Empty;
        }

        var value = cref.Trim();
        if (value.Length > 2 && value[1] == ':')
        {
            var prefix = value[0];
            var rest = value[2..];
            if (prefix == 'T')
            {
                return RenderTypeCref(model, rest, currentPagePath);
            }

            if (model.TryFindMember(value, out var memberType, out var member) && memberType is not null && member is not null)
            {
                var href = LinkRewriter.RelativeUrl(currentPagePath, memberType.PagePath) + "#" + member.Anchor;
                var label = MemberCrefLabel(rest);
                return $"<a class=\"xref\" href=\"{Escape(href)}\"><code>{Escape(label)}</code></a>";
            }

            if (rest.StartsWith("System.", StringComparison.Ordinal) || rest.StartsWith("Microsoft.", StringComparison.Ordinal))
            {
                var typeName = DeclaringTypeFromMemberCref(rest);
                var url = ApiModel.LearnUrl(typeName);
                return $"<a class=\"xref external\" href=\"{Escape(url)}\"><code>{Escape(MemberCrefLabel(rest))}</code></a>";
            }

            var display = rest;
            var paren = display.IndexOf('(');
            if (paren >= 0)
            {
                display = display[..paren];
            }

            display = display.Replace('`', ' ');
            return $"<code class=\"xref\">{Escape(display)}</code>";
        }

        return RenderTypeCref(model, value, currentPagePath);
    }

    private static string RenderTypeCref(ApiModel model, string typeName, string currentPagePath)
    {
        var apiType = model.FindTypeByName(typeName);
        if (apiType is not null)
        {
            var href = LinkRewriter.RelativeUrl(currentPagePath, apiType.PagePath);
            return $"<a class=\"xref\" href=\"{Escape(href)}\"><code>{Escape(apiType.Name)}</code></a>";
        }

        var display = ShortTypeName(typeName);
        if (typeName.StartsWith("System.", StringComparison.Ordinal) || typeName.StartsWith("Microsoft.", StringComparison.Ordinal))
        {
            var url = ApiModel.LearnUrl(typeName);
            return $"<a class=\"xref external\" href=\"{Escape(url)}\"><code>{Escape(display)}</code></a>";
        }

        return $"<code class=\"xref\">{Escape(display)}</code>";
    }

    private static string DeclaringTypeFromMemberCref(string member)
    {
        var paren = member.IndexOf('(');
        var head = paren >= 0 ? member[..paren] : member;
        // Generic method arity is attached with `` and method parameters; the declaring type is before the last dot.
        var lastDot = head.LastIndexOf('.');
        return lastDot > 0 ? head[..lastDot].Replace('+', '.') : head;
    }

    private static string MemberCrefLabel(string member)
    {
        var paren = member.IndexOf('(');
        var head = paren >= 0 ? member[..paren] : member;
        var lastDot = head.LastIndexOf('.');
        var name = lastDot >= 0 ? head[(lastDot + 1)..] : head;
        var arityIndex = name.IndexOf("``", StringComparison.Ordinal);
        if (arityIndex >= 0)
        {
            name = name[..arityIndex] + "<T>";
        }

        return name;
    }

    private static string ShortTypeName(string typeName)
    {
        var value = typeName;
        var genericIndex = value.IndexOf('`');
        if (genericIndex >= 0)
        {
            value = value[..genericIndex];
        }

        var dot = value.LastIndexOf('.');
        return dot >= 0 ? value[(dot + 1)..] : value;
    }

    private static string DisplayTypeName(Type type)
    {
        var keyword = TryKeyword(type);
        if (keyword is not null)
        {
            return keyword;
        }

        var name = type.Name;
        var tick = name.IndexOf('`');
        if (tick >= 0)
        {
            name = name[..tick];
        }

        return name;
    }

    private static string? TryKeyword(Type type) => type.FullName switch
    {
        "System.Boolean" => "bool",
        "System.Byte" => "byte",
        "System.SByte" => "sbyte",
        "System.Char" => "char",
        "System.Decimal" => "decimal",
        "System.Double" => "double",
        "System.Single" => "float",
        "System.Int32" => "int",
        "System.UInt32" => "uint",
        "System.Int64" => "long",
        "System.UInt64" => "ulong",
        "System.Int16" => "short",
        "System.UInt16" => "ushort",
        "System.Object" => "object",
        "System.String" => "string",
        "System.Void" => "void",
        "System.IntPtr" => "nint",
        "System.UIntPtr" => "nuint",
        _ => null,
    };

    private static string RenderTypeDeclaration(ApiModel model, ApiType apiType, string currentPagePath)
    {
        var type = apiType.Type;
        var builder = new StringBuilder();
        if (apiType.IsDelegate)
        {
            var invoke = type.GetMethod("Invoke");
            builder.Append("public delegate ").Append(RenderTypeReference(model, invoke?.ReturnType ?? typeof(void), currentPagePath)).Append(' ').Append(Escape(apiType.DisplayName));
            builder.Append(RenderTypeParameterList(apiType));
            if (invoke is not null)
            {
                builder.Append('(').Append(RenderParametersSignature(model, invoke.GetParameters(), currentPagePath)).Append(')');
            }

            builder.Append(';');
            return builder.ToString();
        }

        builder.Append("public ");
        if (apiType.IsStatic)
        {
            builder.Append("static ");
        }
        else if (apiType.Kind == "class" || apiType.Kind == "record")
        {
            if (apiType.IsAbstract)
            {
                builder.Append("abstract ");
            }
            else if (apiType.IsSealed)
            {
                builder.Append("sealed ");
            }
        }

        builder.Append(Escape(apiType.Kind)).Append(' ').Append(Escape(apiType.Name)).Append(RenderTypeParameterList(apiType));
        var bases = new List<string>();
        if (type.BaseType is not null && type.BaseType != typeof(object) && type.BaseType != typeof(ValueType) && type.BaseType != typeof(Enum) && type.BaseType != typeof(MulticastDelegate) && type.BaseType != typeof(Delegate))
        {
            bases.Add(RenderTypeReference(model, type.BaseType, currentPagePath));
        }

        if (!type.IsEnum)
        {
            foreach (var @interface in type.GetInterfaces().OrderBy(i => i.FullName, StringComparer.Ordinal))
            {
                bases.Add(RenderTypeReference(model, @interface, currentPagePath));
            }
        }

        if (bases.Count > 0)
        {
            builder.Append(" : ").Append(string.Join(", ", bases));
        }

        return builder.ToString();
    }

    private static string RenderTypeParameterList(ApiType apiType)
    {
        if (apiType.TypeParameters.Count == 0)
        {
            return string.Empty;
        }

        return "&lt;" + string.Join(", ", apiType.TypeParameters.Select(p => Escape(p.Name))) + "&gt;";
    }

    private static string RenderRelatedTypes(ApiModel model, ApiType apiType, string currentPagePath)
    {
        var type = apiType.Type;
        var items = new List<string>();
        if (type.BaseType is not null && type.BaseType != typeof(object) && type.BaseType != typeof(ValueType) && type.BaseType != typeof(Enum) && type.BaseType != typeof(MulticastDelegate) && type.BaseType != typeof(Delegate))
        {
            items.Add("<dt>Base type</dt><dd>" + RenderTypeReference(model, type.BaseType, currentPagePath) + "</dd>");
        }

        if (!type.IsEnum && !apiType.IsDelegate)
        {
            var interfaces = type.GetInterfaces().OrderBy(i => i.FullName, StringComparer.Ordinal).ToList();
            if (interfaces.Count > 0)
            {
                items.Add("<dt>Implements</dt><dd>" + string.Join(", ", interfaces.Select(i => RenderTypeReference(model, i, currentPagePath))) + "</dd>");
            }
        }

        var nested = type.GetNestedTypes(BindingFlags.Public).OrderBy(t => t.FullName, StringComparer.Ordinal).ToList();
        if (nested.Count > 0)
        {
            var nestedLinks = new List<string>();
            foreach (var nestedType in nested)
            {
                var nestedApi = model.FindType(nestedType);
                if (nestedApi is not null)
                {
                    var href = LinkRewriter.RelativeUrl(currentPagePath, nestedApi.PagePath);
                    nestedLinks.Add($"<a href=\"{Escape(href)}\"><code>{Escape(nestedApi.DisplayName)}</code></a>");
                }
                else
                {
                    nestedLinks.Add(RenderTypeReference(model, nestedType, currentPagePath));
                }
            }

            items.Add("<dt>Nested types</dt><dd>" + string.Join(", ", nestedLinks) + "</dd>");
        }

        var derived = model.Types.Where(other => other.Type.BaseType == type).OrderBy(t => t.FullName, StringComparer.Ordinal).ToList();
        if (derived.Count > 0)
        {
            var derivedLinks = derived.Select(other =>
            {
                var href = LinkRewriter.RelativeUrl(currentPagePath, other.PagePath);
                return $"<a href=\"{Escape(href)}\"><code>{Escape(other.DisplayName)}</code></a>";
            });
            items.Add("<dt>Derived types</dt><dd>" + string.Join(", ", derivedLinks) + "</dd>");
        }

        if (items.Count == 0)
        {
            return string.Empty;
        }

        return "<section class=\"api-section related-types\" id=\"related-types\"><h2>Related types</h2><dl class=\"related-list\">" + string.Join(string.Empty, items) + "</dl></section>\n";
    }

    private static string RenderSeeAlso(ApiModel model, XmlDocComment? doc, string currentPagePath)
    {
        if (doc is null || doc.SeeAlso.Count == 0)
        {
            return string.Empty;
        }

        var links = new List<string>();
        foreach (var seeAlso in doc.SeeAlso)
        {
            var cref = seeAlso.Attribute("cref")?.Value;
            if (!string.IsNullOrEmpty(cref))
            {
                links.Add("<li>" + RenderCref(model, cref, currentPagePath) + "</li>");
            }
        }

        if (links.Count == 0)
        {
            return string.Empty;
        }

        return "<section class=\"api-section see-also\" id=\"see-also\"><h2>See also</h2><ul>" + string.Join(string.Empty, links) + "</ul></section>\n";
    }

    private static void RenderMemberGroup(StringBuilder builder, ApiModel model, ApiType apiType, string heading, List<ApiMember>? members, string currentPagePath)
    {
        if (members is null || members.Count == 0)
        {
            return;
        }

        var groupId = MarkdownRenderer.Slugify(heading);
        builder.Append("<section class=\"api-section\" id=\"").Append(groupId).Append("\"><h2>").Append(Escape(heading)).Append("</h2>\n");
        foreach (var member in members)
        {
            builder.Append("<article class=\"api-member\" id=\"").Append(Escape(member.Anchor)).Append("\">\n");
            var title = apiType.IsEnum ? member.Name : MemberTitle(apiType, member);
            builder.Append("<h3><a class=\"member-anchor\" href=\"#").Append(Escape(member.Anchor)).Append("\">").Append(Escape(title)).Append("</a></h3>\n");
            builder.Append("<div class=\"api-signature\"><pre><code>").Append(RenderMemberSignature(model, apiType, member, currentPagePath)).Append("</code></pre></div>\n");
            builder.Append("<div class=\"doc-body\">\n");
            builder.Append(apiType.IsEnum && member.Kind == ApiMemberKind.Field
                ? RenderDocBlock(model, member.Doc?.Summary, currentPagePath, "No XML documentation is available for this value.")
                : RenderMemberDocs(model, apiType, member, currentPagePath));
            builder.Append("</div>\n</article>\n");
        }

        builder.Append("</section>\n");
    }

    private static string MemberTitle(ApiType apiType, ApiMember member)
    {
        if (member.Kind == ApiMemberKind.Constructor)
        {
            return apiType.Name + "()";
        }

        return member.Name;
    }

    private static string RenderMemberSignature(ApiModel model, ApiType apiType, ApiMember member, string currentPagePath)
    {
        var builder = new StringBuilder();
        builder.Append("<span class=\"kw\">public</span> ");
        if (member.IsStatic)
        {
            builder.Append("<span class=\"kw\">static</span> ");
        }

        if (member.IsAbstract && member.Kind != ApiMemberKind.Field)
        {
            builder.Append("<span class=\"kw\">abstract</span> ");
        }

        switch (member.Kind)
        {
            case ApiMemberKind.Constructor:
                builder.Append(Escape(apiType.Name)).Append('(').Append(RenderParametersSignature(model, member.Info is ConstructorInfo constructor ? constructor.GetParameters() : [], currentPagePath)).Append(')');
                break;
            case ApiMemberKind.Method:
                builder.Append(RenderTypeReference(model, member.ReturnType ?? typeof(void), currentPagePath)).Append(' ');
                builder.Append(Escape(OperatorName(member.Name)));
                if (member.TypeParameters.Count > 0)
                {
                    builder.Append("&lt;").Append(string.Join(", ", member.TypeParameters.Select(p => Escape(p)))).Append("&gt;");
                }

                builder.Append('(').Append(RenderParametersSignature(model, member.Info is MethodInfo method ? method.GetParameters() : [], currentPagePath)).Append(')');
                break;
            case ApiMemberKind.Property:
                builder.Append(RenderTypeReference(model, member.ReturnType ?? typeof(object), currentPagePath)).Append(' ');
                var property = (PropertyInfo)member.Info;
                builder.Append(Escape(property.Name));
                if (property.GetIndexParameters().Length > 0)
                {
                    builder.Append('[').Append(RenderParametersSignature(model, property.GetIndexParameters(), currentPagePath)).Append(']');
                }

                builder.Append(" { ");
                if (property.GetMethod is not null)
                {
                    builder.Append("get; ");
                }

                if (property.SetMethod is not null)
                {
                    builder.Append("set; ");
                }

                builder.Append('}');
                break;
            case ApiMemberKind.Field:
                if (apiType.IsEnum)
                {
                    builder.Append(Escape(member.Name));
                    if (member.Info is FieldInfo enumField && enumField.IsLiteral)
                    {
                        builder.Append(" = ").Append(Escape(FormatValue(enumField.GetRawConstantValue())));
                    }
                }
                else
                {
                    var field = (FieldInfo)member.Info;
                    if (field.IsLiteral)
                    {
                        builder.Append("<span class=\"kw\">const</span> ");
                    }

                    builder.Append(RenderTypeReference(model, field.FieldType, currentPagePath)).Append(' ').Append(Escape(field.Name));
                }

                break;
            case ApiMemberKind.Event:
                builder.Append("<span class=\"kw\">event</span> ").Append(RenderTypeReference(model, member.ReturnType ?? typeof(object), currentPagePath)).Append(' ').Append(Escape(member.Name));
                break;
        }

        return builder.ToString();
    }

    private static string RenderParametersSignature(ApiModel model, ParameterInfo[] parameters, string currentPagePath)
    {
        if (parameters.Length == 0)
        {
            return string.Empty;
        }

        var builder = new StringBuilder();
        for (var i = 0; i < parameters.Length; i++)
        {
            if (i > 0)
            {
                builder.Append(", ");
            }

            var parameter = parameters[i];
            if (parameter.IsDefined(typeof(ParamArrayAttribute), inherit: false))
            {
                builder.Append("<span class=\"kw\">params</span> ");
            }
            else if (parameter.ParameterType.IsByRef)
            {
                builder.Append(parameter.IsOut ? "<span class=\"kw\">out</span> " : "<span class=\"kw\">ref</span> ");
            }

            var type = parameter.ParameterType.IsByRef ? parameter.ParameterType.GetElementType()! : parameter.ParameterType;
            builder.Append(RenderTypeReference(model, type, currentPagePath)).Append(' ');
            builder.Append("<span class=\"param-name\">").Append(Escape(parameter.Name ?? "arg")).Append("</span>");
            if (parameter.HasDefaultValue)
            {
                builder.Append(" = ").Append(Escape(FormatDefaultValue(parameter.DefaultValue)));
            }
        }

        return builder.ToString();
    }

    private static string RenderMemberDocs(ApiModel model, ApiType apiType, ApiMember member, string currentPagePath)
    {
        var builder = new StringBuilder();
        var doc = member.Doc;
        builder.Append("<div class=\"doc-summary\">").Append(RenderDocBlock(model, doc?.Summary, currentPagePath, "No XML documentation is available for this member.")).Append("</div>");

        if (member.Kind is ApiMemberKind.Method or ApiMemberKind.Constructor && member.Parameters.Count > 0)
        {
            builder.Append("<div class=\"api-parameters\"><h4>Parameters</h4><dl class=\"params\">");
            foreach (var parameter in member.Parameters)
            {
                builder.Append("<dt><code>").Append(Escape(parameter.Name)).Append("</code> <span class=\"param-type\">").Append(RenderTypeReference(model, parameter.Type.IsByRef ? parameter.Type.GetElementType()! : parameter.Type, currentPagePath)).Append("</span></dt><dd>");
                if (doc is not null && doc.Params.TryGetValue(parameter.Name, out var description))
                {
                    builder.Append(RenderInlineNodes(model, description, currentPagePath));
                }

                builder.Append("</dd>");
            }

            builder.Append("</dl></div>");
        }

        if (member.Kind == ApiMemberKind.Method && member.ReturnType is not null && member.ReturnType != typeof(void))
        {
            builder.Append("<div class=\"api-returns\"><h4>Returns</h4><p>").Append(RenderTypeReference(model, member.ReturnType, currentPagePath));
            if (doc?.Returns is not null)
            {
                builder.Append(" — ").Append(RenderInlineNodes(model, doc.Returns, currentPagePath));
            }

            builder.Append("</p></div>");
        }
        else if (doc?.Returns is not null)
        {
            builder.Append("<div class=\"api-returns\"><h4>Returns</h4><p>").Append(RenderInlineNodes(model, doc.Returns, currentPagePath)).Append("</p></div>");
        }

        if (doc?.Remarks is not null)
        {
            builder.Append("<div class=\"doc-remarks\"><h4>Remarks</h4>").Append(RenderDocBlock(model, doc.Remarks, currentPagePath, string.Empty)).Append("</div>");
        }

        if (doc is not null && doc.Exceptions.Count > 0)
        {
            builder.Append("<div class=\"api-exceptions\"><h4>Exceptions</h4><ul>");
            foreach (var (cref, content) in doc.Exceptions)
            {
                builder.Append("<li>");
                if (!string.IsNullOrEmpty(cref))
                {
                    builder.Append(RenderCref(model, cref, currentPagePath)).Append(" — ");
                }

                builder.Append(RenderInlineNodes(model, content, currentPagePath)).Append("</li>");
            }

            builder.Append("</ul></div>");
        }

        if (doc is not null && doc.SeeAlso.Count > 0)
        {
            var links = new List<string>();
            foreach (var seeAlso in doc.SeeAlso)
            {
                var cref = seeAlso.Attribute("cref")?.Value;
                if (!string.IsNullOrEmpty(cref))
                {
                    links.Add("<li>" + RenderCref(model, cref, currentPagePath) + "</li>");
                }
            }

            if (links.Count > 0)
            {
                builder.Append("<div class=\"see-also\"><h4>See also</h4><ul>").Append(string.Join(string.Empty, links)).Append("</ul></div>");
            }
        }

        return builder.ToString();
    }

    public static string RenderDocBlock(ApiModel model, XElement? container, string currentPagePath, string fallback)
    {
        if (container is null)
        {
            return fallback.Length == 0 ? string.Empty : $"<p>{Escape(fallback)}</p>";
        }

        var blockChildren = container.Elements().Where(e => e.Name.LocalName is "para" or "list" or "code").ToList();
        if (blockChildren.Count > 0)
        {
            var builder = new StringBuilder();
            var inlineBuffer = new List<XNode>();
            void FlushInline()
            {
                if (inlineBuffer.Count == 0)
                {
                    return;
                }

                var buffered = RenderInlineNodes(model, new XElement("x", inlineBuffer), currentPagePath);
                if (!string.IsNullOrWhiteSpace(System.Net.WebUtility.HtmlDecode(buffered)))
                {
                    builder.Append("<p>").Append(buffered.Trim()).Append("</p>");
                }

                inlineBuffer.Clear();
            }

            foreach (var node in container.Nodes())
            {
                if (node is XElement element && element.Name.LocalName is "para" or "list" or "code")
                {
                    FlushInline();
                    builder.Append(RenderNode(model, element, currentPagePath));
                }
                else
                {
                    inlineBuffer.Add(node);
                }
            }

            FlushInline();
            var html = builder.ToString();
            return string.IsNullOrWhiteSpace(html) ? (fallback.Length == 0 ? string.Empty : $"<p>{Escape(fallback)}</p>") : html;
        }

        var inline = RenderInlineNodes(model, container, currentPagePath);
        if (string.IsNullOrWhiteSpace(System.Net.WebUtility.HtmlDecode(inline)))
        {
            return fallback.Length == 0 ? string.Empty : $"<p>{Escape(fallback)}</p>";
        }

        return "<p>" + inline.Trim() + "</p>";
    }

    public static string RenderInlineNodes(ApiModel model, XElement container, string currentPagePath, bool plain = false)
    {
        var builder = new StringBuilder();
        foreach (var node in container.Nodes())
        {
            if (node is XText text)
            {
                var normalized = NormalizeWhitespace(text.Value);
                builder.Append(plain ? Escape(normalized) : Escape(normalized));
            }
            else if (node is XElement element)
            {
                builder.Append(RenderNode(model, element, currentPagePath));
            }
        }

        return CleanupInline(builder.ToString());
    }

    private static string RenderNodeRaw(ApiModel model, XNode node, string currentPagePath)
    {
        return node switch
        {
            XText text => Escape(NormalizeWhitespace(text.Value)),
            XElement element => RenderNode(model, element, currentPagePath),
            _ => string.Empty,
        };
    }

    private static string RenderNode(ApiModel model, XElement element, string currentPagePath)
    {
        var tag = element.Name.LocalName;
        switch (tag)
        {
            case "para":
                return "<p>" + RenderInlineNodes(model, new XElement("x", element.Nodes()), currentPagePath).Trim() + "</p>";
            case "c":
                return "<code>" + Escape(element.Value) + "</code>";
            case "code":
                return "<pre><code>" + Escape(element.Value.Trim('\n', '\r', ' ')) + "</code></pre>";
            case "see":
            case "seealso":
                if (element.Attribute("cref")?.Value is { Length: > 0 } cref)
                {
                    var children = RenderInlineNodes(model, element, currentPagePath).Trim();
                    if (children.Length > 0)
                    {
                        var link = RenderCref(model, cref, currentPagePath);
                        // Preserve explicit display text while pointing at the resolved target when possible.
                        if (link.StartsWith("<a ", StringComparison.Ordinal))
                        {
                            var close = link.IndexOf('>');
                            var open = link[..(close + 1)];
                            return open + children + "</a>";
                        }

                        return children;
                    }

                    return RenderCref(model, cref, currentPagePath);
                }

                if (element.Attribute("langword")?.Value is { Length: > 0 } langword)
                {
                    return "<code>" + Escape(langword) + "</code>";
                }

                if (element.Attribute("href")?.Value is { Length: > 0 } href)
                {
                    return "<a href=\"" + Escape(href) + "\">" + RenderInlineNodes(model, element, currentPagePath).Trim() + "</a>";
                }

                return RenderInlineNodes(model, element, currentPagePath).Trim();
            case "paramref":
            case "typeparamref":
                return "<code class=\"paramref\">" + Escape(element.Attribute("name")?.Value ?? string.Empty) + "</code>";
            case "br":
                return "<br>";
            case "list":
                return RenderList(model, element, currentPagePath);
            case "item":
            case "term":
            case "description":
            case "value":
            case "remarks":
            case "returns":
            case "exception":
            case "summary":
            case "typeparam":
            case "param":
                return RenderInlineNodes(model, new XElement("x", element.Nodes()), currentPagePath);
            default:
                return RenderInlineNodes(model, new XElement("x", element.Nodes()), currentPagePath);
        }
    }

    private static string RenderList(ApiModel model, XElement list, string currentPagePath)
    {
        var type = list.Attribute("type")?.Value;
        var items = list.Elements("item").ToList();
        if (type == "table")
        {
            var builder = new StringBuilder("<div class=\"table-wrap\"><table><tbody>");
            foreach (var item in items)
            {
                builder.Append("<tr>");
                foreach (var cell in item.Elements())
                {
                    builder.Append("<td>").Append(RenderInlineNodes(model, cell, currentPagePath).Trim()).Append("</td>");
                }

                builder.Append("</tr>");
            }

            builder.Append("</tbody></table></div>");
            return builder.ToString();
        }

        var ordered = type == "number";
        var output = new StringBuilder(ordered ? "<ol>" : "<ul>");
        foreach (var item in items)
        {
            var term = item.Element("term");
            var description = item.Element("description");
            output.Append("<li>");
            if (term is not null)
            {
                output.Append("<strong>").Append(RenderInlineNodes(model, term, currentPagePath).Trim()).Append("</strong>");
                if (description is not null)
                {
                    output.Append(" — ").Append(RenderInlineNodes(model, description, currentPagePath).Trim());
                }
            }
            else
            {
                output.Append(RenderInlineNodes(model, item, currentPagePath).Trim());
            }

            output.Append("</li>");
        }

        output.Append(ordered ? "</ol>" : "</ul>");
        return output.ToString();
    }

    private static string NormalizeWhitespace(string text) => System.Text.RegularExpressions.Regex.Replace(text, @"\s+", " ");

    private static string CleanupInline(string value)
    {
        return value.Trim();
    }

    private static string Escape(string value) => MarkdownRenderer.EscapeHtml(value);

    private static string FormatDefaultValue(object? value)
    {
        if (value is null || value is DBNull)
        {
            return "null";
        }

        if (value is string text)
        {
            return "\"" + text.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal) + "\"";
        }

        if (value is bool boolean)
        {
            return boolean ? "true" : "false";
        }

        if (value is char ch)
        {
            return "'" + ch + "'";
        }

        return Convert.ToString(value, CultureInfo.InvariantCulture) ?? "default";
    }

    private static string FormatValue(object? value) => FormatDefaultValue(value);

    private static string OperatorName(string name) => name switch
    {
        "op_Addition" => "operator +",
        "op_Subtraction" => "operator -",
        "op_Multiply" => "operator *",
        "op_Division" => "operator /",
        "op_Modulus" => "operator %",
        "op_Equality" => "operator ==",
        "op_Inequality" => "operator !=",
        "op_LessThan" => "operator <",
        "op_LessThanOrEqual" => "operator <=",
        "op_GreaterThan" => "operator >",
        "op_GreaterThanOrEqual" => "operator >=",
        "op_Implicit" => "implicit operator",
        "op_Explicit" => "explicit operator",
        "op_UnaryNegation" => "operator -",
        "op_UnaryPlus" => "operator +",
        "op_LogicalNot" => "operator !",
        "op_BitwiseAnd" => "operator &",
        "op_BitwiseOr" => "operator |",
        "op_ExclusiveOr" => "operator ^",
        _ => name,
    };
}
