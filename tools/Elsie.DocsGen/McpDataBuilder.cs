using System.Globalization;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;

namespace Elsie.DocsGen;

public sealed record McpApiData(string Version, string Source, IReadOnlyList<McpType> Types);

public sealed record McpType(
    string Namespace,
    string Name,
    string FullName,
    string DisplayName,
    string Kind,
    string Signature,
    string Summary,
    string Remarks,
    string PagePath,
    string AssemblyName,
    IReadOnlyList<McpTypeParameter> TypeParameters,
    IReadOnlyList<McpMember> Members);

public sealed record McpTypeParameter(string Name, string Description);

public sealed record McpMember(
    string Kind,
    string Name,
    string Signature,
    string Summary,
    string Remarks,
    string Returns,
    string XmlDocId,
    string Anchor,
    IReadOnlyList<McpParameter> Parameters,
    IReadOnlyList<McpException> Exceptions);

public sealed record McpParameter(string Name, string Type, string Description, bool Optional);

public sealed record McpException(string Type, string Description);

/// <summary>Builds compact, deterministic API data embedded in the Elsie MCP server package.</summary>
public static class McpDataBuilder
{
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = false,
    };

    public static McpApiData Build(ApiModel model, string version)
    {
        var types = model.Types
            .OrderBy(type => type.FullName, StringComparer.Ordinal)
            .Select(BuildType)
            .ToList();
        return new McpApiData(version, "docs/ and built Release assemblies", types);
    }

    public static string Serialize(McpApiData data) =>
        JsonSerializer.Serialize(data, SerializerOptions).Replace("\r\n", "\n", StringComparison.Ordinal) + "\n";

    private static McpType BuildType(ApiType type)
    {
        var typeParameters = type.TypeParameters
            .Select(parameter =>
            {
                var description = type.Doc?.TypeParams.TryGetValue(parameter.Name, out var element) == true
                    ? Flatten(element)
                    : string.Empty;
                return new McpTypeParameter(parameter.Name, description);
            })
            .ToList();

        var members = type.Members
            .Select(member => BuildMember(type, member))
            .ToList();

        return new McpType(
            type.Namespace,
            type.Name,
            type.FullName,
            type.DisplayName,
            type.Kind,
            BuildTypeSignature(type),
            Flatten(type.Doc?.Summary),
            Flatten(type.Doc?.Remarks),
            type.PagePath,
            type.AssemblyName,
            typeParameters,
            members);
    }

    private static McpMember BuildMember(ApiType type, ApiMember member)
    {
        var parameters = member.Parameters
            .Select(parameter => new McpParameter(
                parameter.Name,
                SignatureFormatter.FormatType(parameter.Type),
                member.Doc?.Params.TryGetValue(parameter.Name, out var element) == true ? Flatten(element) : string.Empty,
                parameter.IsOptional))
            .ToList();

        var exceptions = (member.Doc?.Exceptions ?? [])
            .Select(exception => new McpException(
                exception.Cref is null ? "Exception" : XmlDocSet.FriendlyCref(exception.Cref),
                Flatten(exception.Content)))
            .ToList();

        return new McpMember(
            member.Kind.ToString().ToLowerInvariant(),
            member.Name,
            BuildMemberSignature(type, member),
            Flatten(member.Doc?.Summary),
            Flatten(member.Doc?.Remarks),
            Flatten(member.Doc?.Returns),
            member.XmlDocId,
            member.Anchor,
            parameters,
            exceptions);
    }

    private static string BuildTypeSignature(ApiType apiType)
    {
        var type = apiType.Type;
        var typeParameters = apiType.TypeParameters.Count == 0
            ? string.Empty
            : "<" + string.Join(", ", apiType.TypeParameters.Select(parameter => parameter.Name)) + ">";
        var name = apiType.DisplayName + typeParameters;
        if (apiType.IsDelegate)
        {
            var invoke = type.GetMethod("Invoke");
            var returnType = invoke is null ? "void" : SignatureFormatter.FormatType(invoke.ReturnType);
            var parameters = invoke is null ? string.Empty : SignatureFormatter.FormatParameters(invoke.GetParameters(), includeThis: false);
            return $"public delegate {returnType} {name}({parameters})";
        }

        if (type.IsEnum)
        {
            return $"public enum {name}";
        }

        var builder = new StringBuilder("public ");
        if (apiType.IsStatic)
        {
            builder.Append("static ");
        }
        else if (apiType.Kind is "class" or "record")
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

        builder.Append(apiType.Kind).Append(' ').Append(name);
        var bases = new List<string>();
        if (type.BaseType is not null
            && type.BaseType != typeof(object)
            && type.BaseType != typeof(ValueType)
            && type.BaseType != typeof(Enum)
            && type.BaseType != typeof(MulticastDelegate)
            && type.BaseType != typeof(Delegate))
        {
            bases.Add(SignatureFormatter.FormatType(type.BaseType));
        }

        if (!type.IsEnum)
        {
            foreach (var @interface in type.GetInterfaces().OrderBy(i => i.FullName, StringComparer.Ordinal))
            {
                bases.Add(SignatureFormatter.FormatType(@interface));
            }
        }

        if (bases.Count > 0)
        {
            builder.Append(" : ").Append(string.Join(", ", bases));
        }

        return builder.ToString();
    }

    private static string BuildMemberSignature(ApiType type, ApiMember member)
    {
        switch (member.Kind)
        {
            case ApiMemberKind.Constructor:
                return $"public {type.DisplayName}({SignatureFormatter.FormatParameters(member.Parameters, includeThis: false)})";
            case ApiMemberKind.Method:
                {
                    var method = (MethodInfo)member.Info;
                    var returnType = SignatureFormatter.FormatType(member.ReturnType ?? method.ReturnType);
                    var generic = member.TypeParameters.Count == 0
                        ? string.Empty
                        : "<" + string.Join(", ", member.TypeParameters) + ">";
                    var modifiers = member.IsStatic ? "public static " : member.IsAbstract ? "public abstract " : "public ";
                    return $"{modifiers}{returnType} {member.Name}{generic}({SignatureFormatter.FormatParameters(member.Parameters, member.IsExtension)})";
                }
            case ApiMemberKind.Property:
                {
                    var property = (PropertyInfo)member.Info;
                    var modifiers = member.IsStatic ? "public static " : "public ";
                    var accessors = new List<string>();
                    if (property.GetMethod is not null)
                    {
                        accessors.Add("get;");
                    }

                    if (property.SetMethod is not null)
                    {
                        accessors.Add("set;");
                    }

                    var accessorText = accessors.Count == 0 ? string.Empty : " { " + string.Join(' ', accessors) + " }";
                    var indexParameters = property.GetIndexParameters();
                    if (indexParameters.Length > 0)
                    {
                        return $"{modifiers}{SignatureFormatter.FormatType(property.PropertyType)} this[{SignatureFormatter.FormatParameters(indexParameters, includeThis: false)}]{accessorText}";
                    }

                    return $"{modifiers}{SignatureFormatter.FormatType(property.PropertyType)} {member.Name}{accessorText}";
                }
            case ApiMemberKind.Field:
                {
                    var field = (FieldInfo)member.Info;
                    if (type.IsEnum)
                    {
                        return $"{member.Name} = {SignatureFormatter.FormatValue(field.GetRawConstantValue())}";
                    }

                    var modifiers = "public ";
                    if (field.IsLiteral)
                    {
                        modifiers += "const ";
                    }
                    else if (field.IsStatic)
                    {
                        modifiers += "static ";
                    }

                    return $"{modifiers}{SignatureFormatter.FormatType(field.FieldType)} {member.Name}";
                }
            case ApiMemberKind.Event:
                {
                    var @event = (EventInfo)member.Info;
                    var eventType = @event.EventHandlerType is null ? "delegate" : SignatureFormatter.FormatType(@event.EventHandlerType);
                    return $"public event {eventType} {member.Name}";
                }
            default:
                return member.Name;
        }
    }

    private static string Flatten(XElement? element) =>
        element is null ? string.Empty : LlmsBuilder.NormalizeWhitespace(XmlDocSet.Flatten(element));
}

internal static class SignatureFormatter
{
    private static readonly Dictionary<Type, string> s_keywords = new()
    {
        [typeof(void)] = "void",
        [typeof(bool)] = "bool",
        [typeof(byte)] = "byte",
        [typeof(sbyte)] = "sbyte",
        [typeof(short)] = "short",
        [typeof(ushort)] = "ushort",
        [typeof(int)] = "int",
        [typeof(uint)] = "uint",
        [typeof(long)] = "long",
        [typeof(ulong)] = "ulong",
        [typeof(float)] = "float",
        [typeof(double)] = "double",
        [typeof(decimal)] = "decimal",
        [typeof(char)] = "char",
        [typeof(string)] = "string",
        [typeof(object)] = "object",
        [typeof(nint)] = "nint",
        [typeof(nuint)] = "nuint",
    };

    public static string FormatType(Type type)
    {
        if (type.IsByRef)
        {
            return FormatType(type.GetElementType()!);
        }

        if (type.IsArray)
        {
            var suffix = "[" + new string(',', type.GetArrayRank() - 1) + "]";
            return FormatType(type.GetElementType()!) + suffix;
        }

        if (type.IsPointer)
        {
            return FormatType(type.GetElementType()!) + "*";
        }

        if (Nullable.GetUnderlyingType(type) is { } nullable)
        {
            return FormatType(nullable) + "?";
        }

        if (type.IsGenericParameter)
        {
            return type.Name;
        }

        if (s_keywords.TryGetValue(type, out var keyword))
        {
            return keyword;
        }

        if (type.IsGenericType)
        {
            var definition = type.GetGenericTypeDefinition();
            if (definition == typeof(Nullable<>))
            {
                return FormatType(type.GetGenericArguments()[0]) + "?";
            }

            var name = type.Name;
            var tick = name.IndexOf('`', StringComparison.Ordinal);
            if (tick >= 0)
            {
                name = name[..tick];
            }

            if (type.IsNested && type.DeclaringType is not null)
            {
                name = FormatType(type.DeclaringType) + "." + name;
            }

            var arguments = string.Join(", ", type.GetGenericArguments().Select(FormatType));
            return $"{name}<{arguments}>";
        }

        if (type.IsNested && type.DeclaringType is not null)
        {
            return FormatType(type.DeclaringType) + "." + type.Name;
        }

        return type.Name;
    }

    public static string FormatParameters(IReadOnlyList<ApiParameter> parameters, bool includeThis) =>
        string.Join(", ", parameters.Select((parameter, index) => FormatParameter(parameter, includeThis && index == 0)));

    public static string FormatParameters(ParameterInfo[] parameters, bool includeThis)
    {
        var parts = new List<string>(parameters.Length);
        for (var i = 0; i < parameters.Length; i++)
        {
            var parameter = parameters[i];
            var type = FormatType(parameter.ParameterType);
            if (includeThis && i == 0)
            {
                type = "this " + type;
            }

            var name = parameter.Name ?? "arg" + i.ToString(CultureInfo.InvariantCulture);
            var prefix = parameter.IsOut && !parameter.ParameterType.IsByRef ? "out " : parameter.ParameterType.IsByRef && parameter.IsOut ? "out " : string.Empty;
            var text = prefix + type + " " + name;
            if (parameter.HasDefaultValue)
            {
                text += " = " + FormatValue(parameter.DefaultValue);
            }

            parts.Add(text);
        }

        return string.Join(", ", parts);
    }

    private static string FormatParameter(ApiParameter parameter, bool isThis)
    {
        var type = FormatType(parameter.Type);
        if (isThis)
        {
            type = "this " + type;
        }

        var prefix = parameter.IsParams ? "params " : parameter.IsOut ? "out " : string.Empty;
        var text = prefix + type + " " + parameter.Name;
        if (parameter.IsOptional && parameter.HasDefaultValue)
        {
            text += " = " + FormatValue(parameter.DefaultValue);
        }

        return text;
    }

    public static string FormatValue(object? value)
    {
        switch (value)
        {
            case null:
                return "null";
            case string text:
                return "\"" + text.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal) + "\"";
            case char ch:
                return "'" + ch + "'";
            case bool flag:
                return flag ? "true" : "false";
            case Enum enumValue:
                return enumValue.GetType().Name + "." + enumValue;
            case IFormattable formattable:
                return formattable.ToString(null, CultureInfo.InvariantCulture);
            default:
                return value.ToString() ?? "null";
        }
    }
}
