using System.Reflection;
using System.Text;

namespace Elsie.DocsGen;

/// <summary>Builds compiler XML documentation member IDs for reflection members.</summary>
public static class XmlDocId
{
    public static string ForType(Type type)
    {
        var name = (type.FullName ?? type.Name).Replace('+', '.');
        return "T:" + name;
    }

    public static string ForMember(MemberInfo member) => member switch
    {
        Type type => ForType(type),
        MethodBase method => ForMethod(method),
        PropertyInfo property => ForProperty(property),
        FieldInfo field => "F:" + TypeName(field.DeclaringType!, null, null) + "." + field.Name,
        EventInfo @event => "E:" + DeclaringTypeName(@event.DeclaringType!) + "." + @event.Name,
        _ => throw new ArgumentException($"Unsupported member type {member.MemberType}", nameof(member)),
    };

    public static string ForMethod(MethodBase method)
    {
        var declaring = method.DeclaringType!;
        var builder = new StringBuilder("M:");
        builder.Append(DeclaringTypeName(declaring));
        builder.Append('.');
        if (method is ConstructorInfo constructor)
        {
            builder.Append(constructor.IsStatic ? "#cctor" : "#ctor");
        }
        else
        {
            builder.Append(method.Name);
            if (method.IsGenericMethod)
            {
                builder.Append("``");
                builder.Append(method.GetGenericArguments().Length);
            }
        }

        var parameters = method.GetParameters();
        if (parameters.Length > 0)
        {
            builder.Append('(');
            for (var i = 0; i < parameters.Length; i++)
            {
                if (i > 0)
                {
                    builder.Append(',');
                }

                builder.Append(TypeName(parameters[i].ParameterType, method, declaring));
            }

            builder.Append(')');
        }

        return builder.ToString();
    }

    public static string ForProperty(PropertyInfo property)
    {
        var builder = new StringBuilder("P:");
        builder.Append(DeclaringTypeName(property.DeclaringType!));
        builder.Append('.');
        builder.Append(property.Name);
        var index = property.GetIndexParameters();
        if (index.Length > 0)
        {
            builder.Append('(');
            for (var i = 0; i < index.Length; i++)
            {
                if (i > 0)
                {
                    builder.Append(',');
                }

                builder.Append(TypeName(index[i].ParameterType, null, property.DeclaringType));
            }

            builder.Append(')');
        }

        return builder.ToString();
    }

    private static string DeclaringTypeName(Type type)
    {
        return (type.FullName ?? type.Name).Replace('+', '.');
    }

    private static string TypeName(Type type, MethodBase? methodContext, Type? declaringType)
    {
        if (type.IsByRef)
        {
            return TypeName(type.GetElementType()!, methodContext, declaringType) + "@";
        }

        if (type.IsPointer)
        {
            return TypeName(type.GetElementType()!, methodContext, declaringType) + "*";
        }

        if (type.IsArray)
        {
            var rank = type.GetArrayRank();
            var suffix = rank == 1 ? "[]" : "[" + new string(',', rank - 1) + "]";
            return TypeName(type.GetElementType()!, methodContext, declaringType) + suffix;
        }

        if (type.IsGenericParameter)
        {
            if (type.DeclaringMethod is not null || (methodContext?.IsGenericMethod == true && type.DeclaringMethod is not null))
            {
                return "``" + type.GenericParameterPosition;
            }

            return "`" + type.GenericParameterPosition;
        }

        if (type.IsGenericType)
        {
            var definition = type.GetGenericTypeDefinition();
            var name = definition.FullName ?? definition.Name;
            name = System.Text.RegularExpressions.Regex.Replace(name, "`\\d+", string.Empty).Replace('+', '.');
            var arguments = type.GetGenericArguments();
            var builder = new StringBuilder(name);
            builder.Append('{');
            for (var i = 0; i < arguments.Length; i++)
            {
                if (i > 0)
                {
                    builder.Append(',');
                }

                builder.Append(TypeName(arguments[i], methodContext, declaringType));
            }

            builder.Append('}');
            return builder.ToString();
        }

        return (type.FullName ?? type.Name).Replace('+', '.');
    }

    /// <summary>Returns the namespace-qualified type name used in cref attributes and XML URLs.</summary>
    public static string TypeFullName(Type type) => (type.FullName ?? type.Name).Replace('+', '.');
}
