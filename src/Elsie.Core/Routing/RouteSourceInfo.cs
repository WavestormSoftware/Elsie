using System.Diagnostics;
using System.Reflection;

namespace Elsie.Routing;

/// <summary>
/// Captures handler and source location metadata for tooling (route listings, diagnostics).
/// </summary>
internal static class RouteSourceInfo
{
    public static void Capture(RouteDescriptor descriptor, Delegate handler)
    {
        ArgumentNullException.ThrowIfNull(descriptor);
        ArgumentNullException.ThrowIfNull(handler);

        descriptor.HandlerName = DescribeHandler(handler.Method);
        descriptor.SourceFile = FindSourceFile();
    }

    internal static string DescribeHandler(MethodInfo method)
    {
        var declaringType = FindUserType(method.DeclaringType);
        var methodName = method.Name;
        var memberName = methodName;

        if (methodName.StartsWith('<'))
        {
            var close = methodName.IndexOf('>', 1);
            memberName = close > 1 ? methodName[1..close] : string.Empty;
        }

        var typeName = FriendlyTypeName(declaringType);
        if (string.IsNullOrEmpty(memberName) || memberName == ".ctor")
        {
            return typeName ?? "handler";
        }

        // Compiler-generated local function names look like <Outer>g__Name|0_0.
        if (memberName.StartsWith("g__", StringComparison.Ordinal))
        {
            var pipe = memberName.IndexOf('|', StringComparison.Ordinal);
            memberName = pipe > 3 ? memberName[3..pipe] : memberName;
        }

        if (typeName is null)
        {
            return memberName;
        }

        return $"{typeName}.{memberName}";
    }

    private static Type? FindUserType(Type? type)
    {
        while (type is not null && type.Name.StartsWith('<'))
        {
            type = type.DeclaringType;
        }

        return type;
    }

    private static string? FriendlyTypeName(Type? type)
    {
        if (type is null)
        {
            return null;
        }

        var name = type.Name;
        var tick = name.IndexOf('`', StringComparison.Ordinal);
        if (tick > 0)
        {
            name = name[..tick];
        }

        if (type.IsNested && type.DeclaringType is { } declaring)
        {
            var outer = FriendlyTypeName(declaring);
            if (outer is not null)
            {
                return $"{outer}.{name}";
            }
        }

        return name;
    }

    private static string? FindSourceFile()
    {
        var trace = new StackTrace(fNeedFileInfo: true);
        foreach (var frame in trace.GetFrames())
        {
            var file = frame.GetFileName();
            if (string.IsNullOrEmpty(file))
            {
                continue;
            }

            var method = frame.GetMethod();
            var assemblyName = method?.DeclaringType?.Assembly.GetName().Name;
            if (assemblyName is "Elsie.Core" or "Elsie.Web")
            {
                continue;
            }

            return file;
        }

        return null;
    }
}
