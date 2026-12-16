using System.CodeDom.Compiler;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using System.Xml.Linq;

namespace Elsie.DocsGen;

public enum ApiMemberKind
{
    Constructor,
    Field,
    Property,
    Method,
    Event,
}

public sealed class ApiParameter
{
    public required string Name { get; init; }
    public required Type Type { get; init; }
    public bool IsOut { get; init; }
    public bool IsOptional { get; init; }
    public bool IsParams { get; init; }
    public bool HasDefaultValue { get; init; }
    public object? DefaultValue { get; init; }
}

public sealed class ApiMember
{
    public required ApiMemberKind Kind { get; init; }
    public required MemberInfo Info { get; init; }
    public required string Name { get; init; }
    public required string XmlDocId { get; init; }
    public required string Anchor { get; init; }
    public XmlDocComment? Doc { get; init; }
    public Type? ReturnType { get; init; }
    public IReadOnlyList<ApiParameter> Parameters { get; init; } = [];
    public IReadOnlyList<string> TypeParameters { get; init; } = [];
    public bool IsStatic { get; init; }
    public bool IsAbstract { get; init; }
    public bool IsExtension { get; init; }
}

public sealed class ApiType
{
    public required Type Type { get; init; }
    public required string FullName { get; init; }
    public required string DocumentationName { get; init; }
    public required string Name { get; init; }
    public required string DisplayName { get; init; }
    public required string Namespace { get; init; }
    public required string Kind { get; init; }
    public required string PagePath { get; init; }
    public required string AssemblyName { get; init; }
    public XmlDocComment? Doc { get; init; }
    public IReadOnlyList<ApiMember> Members { get; init; } = [];
    public IReadOnlyList<ApiParameter> TypeParameters { get; init; } = [];
    public bool IsRecord { get; init; }
    public bool IsDelegate { get; init; }
    public bool IsEnum => Type.IsEnum;
    public bool IsStatic { get; init; }
    public bool IsAbstract { get; init; }
    public bool IsSealed { get; init; }
}

public sealed class ApiNamespace
{
    public required string Name { get; init; }
    public required string PagePath { get; init; }
    public required IReadOnlyList<ApiType> Types { get; init; }
}

public static class ApiPaths
{
    public static string TypePage(string ns, string nameForPath)
    {
        var nsSlug = string.IsNullOrEmpty(ns) ? "global" : MarkdownRenderer.Slugify(ns);
        var typeSlug = MarkdownRenderer.Slugify(nameForPath);
        return $"api/type/{nsSlug}/{typeSlug}.html";
    }

    public static string NamespacePage(string ns)
    {
        var slug = string.IsNullOrEmpty(ns) ? "global" : MarkdownRenderer.Slugify(ns);
        return $"api/namespace/{slug}.html";
    }
}

public sealed class ApiModel
{
    private readonly Dictionary<string, ApiType> _typesByDocName;
    private readonly Dictionary<string, ApiMember> _membersById;
    private readonly HashSet<string> _loadedAssemblyNames;
    private readonly List<ApiType> _types;
    private readonly List<ApiNamespace> _namespaces;
    private readonly List<string> _missingDocs;

    private ApiModel(
        List<ApiType> types,
        List<ApiNamespace> namespaces,
        List<string> missingDocs,
        HashSet<string> loadedAssemblyNames)
    {
        _types = types;
        _namespaces = namespaces;
        _missingDocs = missingDocs;
        _loadedAssemblyNames = loadedAssemblyNames;
        _typesByDocName = new Dictionary<string, ApiType>(StringComparer.Ordinal);
        _membersById = new Dictionary<string, ApiMember>(StringComparer.Ordinal);
        foreach (var type in types)
        {
            _typesByDocName[type.DocumentationName] = type;
            if (!string.IsNullOrEmpty(type.FullName))
            {
                _typesByDocName[type.FullName] = type;
            }

            foreach (var member in type.Members)
            {
                _membersById[member.XmlDocId] = member;
            }
        }
    }

    public IReadOnlyList<ApiType> Types => _types;
    public IReadOnlyList<ApiNamespace> Namespaces => _namespaces;
    public IReadOnlyList<string> MissingDocs => _missingDocs;
    public IReadOnlySet<string> LoadedAssemblyNames => _loadedAssemblyNames;

    public ApiType? FindType(Type type)
    {
        var definition = type.IsGenericType ? type.GetGenericTypeDefinition() : type;
        return FindTypeByName(XmlDocId.TypeFullName(definition));
    }

    public ApiType? FindTypeByName(string documentationName) =>
        _typesByDocName.TryGetValue(documentationName, out var type) ? type : null;

    public bool TryFindMember(string xmlDocId, out ApiType? type, out ApiMember? member)
    {
        if (_membersById.TryGetValue(xmlDocId, out var found))
        {
            member = found;
            type = _types.FirstOrDefault(t => t.Members.Contains(found));
            return true;
        }

        member = null;
        type = null;
        return false;
    }

    public static ApiModel Build(IEnumerable<string> assemblyPaths, IEnumerable<string>? probeDirectories = null)
    {
        var paths = assemblyPaths
            .Where(path => !string.IsNullOrWhiteSpace(path))
            .Select(Path.GetFullPath)
            .Where(File.Exists)
            .Distinct(StringComparer.Ordinal)
            .OrderBy(path => path, StringComparer.Ordinal)
            .ToList();

        var probe = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var directory in paths.Select(Path.GetDirectoryName).Concat(probeDirectories ?? []).Where(d => !string.IsNullOrEmpty(d)).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (!Directory.Exists(directory))
            {
                continue;
            }

            foreach (var dll in Directory.EnumerateFiles(directory!, "*.dll", SearchOption.TopDirectoryOnly).OrderBy(p => p, StringComparer.Ordinal))
            {
                var name = Path.GetFileNameWithoutExtension(dll);
                probe.TryAdd(name, dll);
            }
        }

        AssemblyLoadContext.Default.Resolving += (context, name) =>
        {
            if (name.Name is not null)
            {
                if (probe.TryGetValue(name.Name, out var found))
                {
                    return context.LoadFromAssemblyPath(found);
                }

                var nugetPath = FindNuGetAssembly(name.Name, name.Version);
                if (nugetPath is not null)
                {
                    probe[name.Name] = nugetPath;
                    return context.LoadFromAssemblyPath(nugetPath);
                }
            }

            return null;
        };

        var assemblies = new List<(Assembly Assembly, XmlDocSet Docs, string Path)>();
        var loadedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var path in paths)
        {
            try
            {
                var simpleName = AssemblyName.GetAssemblyName(path).Name ?? Path.GetFileNameWithoutExtension(path);
                if (!loadedNames.Add(simpleName))
                {
                    continue;
                }

                var assembly = AssemblyLoadContext.Default.Assemblies
                    .FirstOrDefault(loaded => string.Equals(loaded.Location, path, StringComparison.OrdinalIgnoreCase))
                    ?? AssemblyLoadContext.Default.LoadFromAssemblyPath(path);
                var docs = XmlDocSet.Load(Path.ChangeExtension(path, ".xml"));
                assemblies.Add((assembly, docs, path));
            }
            catch (Exception ex) when (ex is BadImageFormatException or FileLoadException or IOException)
            {
                // Skip files that are not managed assemblies we can load.
            }
        }

        var types = new List<ApiType>();
        var seenTypeNames = new HashSet<string>(StringComparer.Ordinal);
        var missingDocs = new List<string>();
        var loadedAssemblyNames = new HashSet<string>(StringComparer.Ordinal);
        var mergedDocs = XmlDocSet.Merge(assemblies.Select(item => item.Docs));
        foreach (var (assembly, _, _) in assemblies)
        {
            loadedAssemblyNames.Add(assembly.GetName().Name!);
            foreach (var type in GetLoadableTypes(assembly))
            {
                if (!IsPublicType(type))
                {
                    continue;
                }

                var displayFullName = type.FullName ?? type.Name;
                if (displayFullName.Contains('<') || displayFullName.Contains('>'))
                {
                    continue;
                }

                var documentationName = XmlDocId.TypeFullName(type);
                if (!seenTypeNames.Add(documentationName))
                {
                    continue;
                }

                var namespaceName = type.Namespace ?? string.Empty;
                var typeDocId = XmlDocId.ForType(type);
                mergedDocs.TryGet(typeDocId, out var typeDoc);
                if (typeDoc is null || !typeDoc.HasSummary)
                {
                    missingDocs.Add($"Missing XML docs for type {documentationName}");
                }

                var isRecord = DetectRecord(type);
                var isDelegate = typeof(Delegate).IsAssignableFrom(type) && type != typeof(Delegate) && type != typeof(MulticastDelegate);
                var kind = isDelegate ? "delegate" : type.IsEnum ? "enum" : type.IsInterface ? "interface" : type.IsValueType ? (isRecord ? "record struct" : "struct") : (isRecord ? "record" : "class");
                var isStatic = type.IsAbstract && type.IsSealed && !type.IsValueType && !isDelegate;
                var name = StripArity(type.Name);
                var nestedPath = string.IsNullOrEmpty(namespaceName) ? displayFullName.Replace('+', '.') : displayFullName[(namespaceName.Length + 1)..].Replace('+', '.');
                var pagePath = ApiPaths.TypePage(namespaceName, nestedPath);
                var displayName = nestedPath.Replace('+', '.');

                var members = BuildMembers(type, mergedDocs, missingDocs, isDelegate);
                var typeParameters = BuildTypeParameters(type);

                types.Add(new ApiType
                {
                    Type = type,
                    FullName = displayFullName.Replace('+', '.'),
                    DocumentationName = documentationName,
                    Name = name,
                    DisplayName = displayName,
                    Namespace = namespaceName,
                    Kind = kind,
                    PagePath = pagePath,
                    AssemblyName = assembly.GetName().Name ?? string.Empty,
                    Doc = typeDoc,
                    Members = members,
                    TypeParameters = typeParameters,
                    IsRecord = isRecord,
                    IsDelegate = isDelegate,
                    IsStatic = isStatic,
                    IsAbstract = type.IsAbstract,
                    IsSealed = type.IsSealed,
                });
            }
        }

        types.Sort((a, b) => StringComparer.Ordinal.Compare(a.FullName, b.FullName));
        var namespaces = types
            .GroupBy(type => type.Namespace, StringComparer.Ordinal)
            .OrderBy(group => group.Key, StringComparer.Ordinal)
            .Select(group => new ApiNamespace
            {
                Name = group.Key,
                PagePath = ApiPaths.NamespacePage(group.Key),
                Types = [.. group.OrderBy(type => type.Name, StringComparer.Ordinal).ThenBy(type => type.FullName, StringComparer.Ordinal)],
            })
            .ToList();
        missingDocs.Sort(StringComparer.Ordinal);

        return new ApiModel(types, namespaces, missingDocs, loadedAssemblyNames);
    }

    public static ApiModel BuildFromAssembly(Assembly assembly, string? xmlPath = null, IEnumerable<string>? probeDirectories = null)
    {
        var location = assembly.Location;
        var paths = new List<string> { location };
        if (!string.IsNullOrEmpty(xmlPath) && !string.Equals(Path.ChangeExtension(location, ".xml"), Path.GetFullPath(xmlPath), StringComparison.Ordinal))
        {
            // The adjacent XML file is the normal case; loading a custom XML is handled by callers that copy it beside the assembly.
        }

        return Build(paths, probeDirectories);
    }

    public static IReadOnlyList<string> DiscoverAssemblies(string repositoryRoot, string configuration = "Release")
    {
        var result = new List<string>();
        var srcRoot = Path.Combine(repositoryRoot, "src");
        if (!Directory.Exists(srcRoot))
        {
            return result;
        }

        foreach (var projectDir in Directory.EnumerateDirectories(srcRoot).OrderBy(path => path, StringComparer.Ordinal))
        {
            var csproj = Directory.EnumerateFiles(projectDir, "*.csproj", SearchOption.TopDirectoryOnly)
                .OrderBy(path => path, StringComparer.Ordinal)
                .FirstOrDefault();
            if (csproj is null)
            {
                continue;
            }

            XDocument project;
            try
            {
                project = XDocument.Load(csproj);
            }
            catch (Exception)
            {
                continue;
            }

            var assemblyName = project.Descendants().FirstOrDefault(element => element.Name.LocalName == "AssemblyName")?.Value;
            if (string.IsNullOrWhiteSpace(assemblyName))
            {
                assemblyName = Path.GetFileNameWithoutExtension(csproj);
            }

            var outputDir = Path.Combine(projectDir, "bin", configuration, "net10.0");
            var dll = Path.Combine(outputDir, assemblyName + ".dll");
            var xml = Path.ChangeExtension(dll, ".xml");
            if (File.Exists(dll) && File.Exists(xml))
            {
                result.Add(dll);
            }
        }

        return result;
    }

    private static string? FindNuGetAssembly(string assemblyName, Version? requestedVersion)
    {
        var packagesRoot = Environment.GetEnvironmentVariable("NUGET_PACKAGES");
        if (string.IsNullOrWhiteSpace(packagesRoot))
        {
            var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            packagesRoot = Path.Combine(profile, ".nuget", "packages");
        }

        var packageDir = Path.Combine(packagesRoot, assemblyName.ToLowerInvariant());
        if (!Directory.Exists(packageDir))
        {
            return null;
        }

        var preferredFrameworks = new[] { "net10.0", "net9.0", "net8.0", "netstandard2.1", "netstandard2.0", "netstandard", "net462" };
        string? fallback = null;
        foreach (var versionDir in Directory.EnumerateDirectories(packageDir)
            .OrderByDescending(path => Path.GetFileName(path), VersionFolderComparer.Instance))
        {
            var libDir = Path.Combine(versionDir, "lib");
            if (!Directory.Exists(libDir))
            {
                continue;
            }

            foreach (var framework in preferredFrameworks)
            {
                var candidate = Path.Combine(libDir, framework, assemblyName + ".dll");
                if (!File.Exists(candidate))
                {
                    continue;
                }

                if (requestedVersion is null || AssemblyName.GetAssemblyName(candidate).Version == requestedVersion)
                {
                    return candidate;
                }

                fallback ??= candidate;
            }
        }

        return fallback;
    }

    private sealed class VersionFolderComparer : IComparer<string>
    {
        public static readonly VersionFolderComparer Instance = new();

        public int Compare(string? x, string? y)
        {
            if (ReferenceEquals(x, y))
            {
                return 0;
            }

            if (x is null)
            {
                return -1;
            }

            if (y is null)
            {
                return 1;
            }

            var xParts = x.Split('-', 2);
            var yParts = y.Split('-', 2);
            var xNumbers = xParts[0].Split('.');
            var yNumbers = yParts[0].Split('.');
            var count = Math.Max(xNumbers.Length, yNumbers.Length);
            for (var i = 0; i < count; i++)
            {
                var xNumber = i < xNumbers.Length && int.TryParse(xNumbers[i], out var parsedX) ? parsedX : 0;
                var yNumber = i < yNumbers.Length && int.TryParse(yNumbers[i], out var parsedY) ? parsedY : 0;
                if (xNumber != yNumber)
                {
                    return xNumber.CompareTo(yNumber);
                }
            }

            var xPrerelease = xParts.Length > 1;
            var yPrerelease = yParts.Length > 1;
            if (xPrerelease != yPrerelease)
            {
                return xPrerelease ? -1 : 1;
            }

            return xPrerelease ? StringComparer.Ordinal.Compare(xParts[1], yParts[1]) : 0;
        }
    }

    public static IReadOnlyList<string> DiscoverProbeDirectories(string repositoryRoot, string configuration = "Release")
    {
        var srcRoot = Path.Combine(repositoryRoot, "src");
        if (!Directory.Exists(srcRoot))
        {
            return [];
        }

        return Directory.EnumerateDirectories(srcRoot)
            .Select(dir => Path.Combine(dir, "bin", configuration, "net10.0"))
            .Where(Directory.Exists)
            .OrderBy(path => path, StringComparer.Ordinal)
            .ToList();
    }

    public static bool IsMicrosoftType(Type type)
    {
        var ns = type.Namespace ?? string.Empty;
        var assembly = type.Assembly.GetName().Name ?? string.Empty;
        return ns == "System" || ns.StartsWith("System.", StringComparison.Ordinal)
            || ns == "Microsoft" || ns.StartsWith("Microsoft.", StringComparison.Ordinal)
            || assembly == "System" || assembly.StartsWith("System.", StringComparison.Ordinal)
            || assembly == "Microsoft" || assembly.StartsWith("Microsoft.", StringComparison.Ordinal)
            || assembly == "netstandard" || assembly == "mscorlib";
    }

    public static string LearnUrl(Type type)
    {
        var definition = type.IsGenericType ? type.GetGenericTypeDefinition() : type;
        var name = (definition.FullName ?? definition.Name).ToLowerInvariant();
        name = name.Replace('+', '.').Replace('`', '-');
        return "https://learn.microsoft.com/dotnet/api/" + name;
    }

    public static string LearnUrl(string documentationTypeName)
    {
        var name = documentationTypeName.ToLowerInvariant().Replace('+', '.').Replace('`', '-');
        return "https://learn.microsoft.com/dotnet/api/" + name;
    }

    private static IEnumerable<Type> GetLoadableTypes(Assembly assembly)
    {
        try
        {
            return assembly.GetTypes();
        }
        catch (ReflectionTypeLoadException ex)
        {
            return ex.Types.Where(type => type is not null)!;
        }
        catch (Exception)
        {
            return [];
        }
    }

    private static bool IsPublicType(Type type)
    {
        if (!(type.IsPublic || type.IsNestedPublic))
        {
            return false;
        }

        if (type.IsDefined(typeof(CompilerGeneratedAttribute), inherit: false)
            || type.IsDefined(typeof(GeneratedCodeAttribute), inherit: false))
        {
            return false;
        }

        for (var parent = type.DeclaringType; parent is not null; parent = parent.DeclaringType)
        {
            if (parent.IsDefined(typeof(GeneratedCodeAttribute), inherit: false))
            {
                return false;
            }
        }

        if (type.Name.Contains('<') || type.Name.Contains('>'))
        {
            return false;
        }

        // Protobuf/gRPC reflection wire types are generated from .proto definitions, not authored API.
        var ns = type.Namespace ?? string.Empty;
        if (ns == "Grpc.Reflection" || ns.StartsWith("Grpc.Reflection.", StringComparison.Ordinal))
        {
            return false;
        }

        return true;
    }

    private static string StripArity(string name)
    {
        var index = name.IndexOf('`');
        return index >= 0 ? name[..index] : name;
    }

    private static bool DetectRecord(Type type)
    {
        try
        {
            var equalityContract = type.GetProperty("EqualityContract", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.DeclaredOnly);
            var clone = type.GetMethod("<Clone>$", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
            return equalityContract is not null && clone is not null;
        }
        catch (Exception)
        {
            return false;
        }
    }

    private static IReadOnlyList<ApiParameter> BuildTypeParameters(Type type)
    {
        var parameters = new List<ApiParameter>();
        foreach (var argument in type.GetGenericArguments())
        {
            if (!argument.IsGenericParameter)
            {
                continue;
            }

            parameters.Add(new ApiParameter
            {
                Name = argument.Name,
                Type = argument,
            });
        }

        return parameters;
    }

    private static IReadOnlyList<ApiParameter> BuildParameters(ParameterInfo[] parameters)
    {
        return parameters.Select(parameter =>
        {
            object? defaultValue = null;
            if (parameter.HasDefaultValue)
            {
                defaultValue = parameter.DefaultValue;
            }

            return new ApiParameter
            {
                Name = parameter.Name ?? "arg",
                Type = parameter.ParameterType,
                IsOut = parameter.ParameterType.IsByRef && parameter.IsOut,
                IsOptional = parameter.IsOptional,
                IsParams = parameter.IsDefined(typeof(ParamArrayAttribute), inherit: false),
                HasDefaultValue = parameter.HasDefaultValue,
                DefaultValue = defaultValue,
            };
        }).ToList();
    }

    private static IReadOnlyList<ApiMember> BuildMembers(Type type, XmlDocSet docs, List<string> missingDocs, bool isDelegate)
    {
        if (isDelegate)
        {
            return [];
        }

        var members = new List<ApiMember>();
        const BindingFlags flags = BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;

        if (!type.IsEnum && !type.IsInterface)
        {
            foreach (var constructor in type.GetConstructors(flags).OrderBy(c => XmlDocId.ForMethod(c), StringComparer.Ordinal))
            {
                if (IsGeneratedMember(constructor))
                {
                    continue;
                }

                var id = XmlDocId.ForMethod(constructor);
                var doc = ResolveMemberDoc(type, constructor, docs, []);
                if (doc is null || !doc.HasSummary)
                {
                    // Implicit default constructors are synthesized by the compiler and have no XML comment to require.
                    if (constructor.GetParameters().Length == 0 && type.GetConstructors(flags).Length == 1)
                    {
                        continue;
                    }

                    missingDocs.Add($"Missing XML docs for member {FormatMissingMember(type, constructor, id)}");
                }

                members.Add(CreateMember(ApiMemberKind.Constructor, constructor, id, doc, type.Name, constructor.GetParameters(), constructor.IsStatic, constructor.IsAbstract));
            }
        }

        foreach (var field in type.GetFields(flags).OrderBy(f => f.MetadataToken))
        {
            if (field.Name == "value__" || field.Name.Contains('<') || IsGeneratedMember(field))
            {
                continue;
            }

            var id = XmlDocId.ForMember(field);
            var doc = ResolveMemberDoc(type, field, docs, []);
            if (doc is null || !doc.HasSummary)
            {
                missingDocs.Add($"Missing XML docs for member {FormatMissingMember(type, field, id)}");
            }

            members.Add(new ApiMember
            {
                Kind = ApiMemberKind.Field,
                Info = field,
                Name = field.Name,
                XmlDocId = id,
                Anchor = AnchorFor(id),
                Doc = doc,
                ReturnType = field.FieldType,
                IsStatic = field.IsStatic,
            });
        }

        foreach (var property in type.GetProperties(flags).OrderBy(p => p.Name, StringComparer.Ordinal).ThenBy(p => XmlDocId.ForProperty(p), StringComparer.Ordinal))
        {
            if (property.Name.Contains('<') || property.GetIndexParameters().Any(p => p.Name?.Contains('<') == true))
            {
                continue;
            }

            if (IsGeneratedMember(property)
                || property.GetMethod?.IsDefined(typeof(CompilerGeneratedAttribute), inherit: false) == true)
            {
                continue;
            }

            var id = XmlDocId.ForProperty(property);
            var doc = ResolveMemberDoc(type, property, docs, []);
            if (doc is null || !doc.HasSummary)
            {
                var synthetic = property.GetMethod is null || (property.DeclaringType is not null && DetectRecord(property.DeclaringType) && property.GetMethod.IsDefined(typeof(CompilerGeneratedAttribute), inherit: false));
                if (synthetic)
                {
                    continue;
                }

                missingDocs.Add($"Missing XML docs for member {FormatMissingMember(type, property, id)}");
            }

            members.Add(CreateMember(ApiMemberKind.Property, property, id, doc, property.Name, property.GetIndexParameters(), property.GetMethod?.IsStatic == true || property.SetMethod?.IsStatic == true, property.GetMethod?.IsAbstract == true));
        }

        foreach (var method in type.GetMethods(flags).OrderBy(m => m.Name, StringComparer.Ordinal).ThenBy(m => XmlDocId.ForMethod(m), StringComparer.Ordinal))
        {
            if (method.IsSpecialName && !method.Name.StartsWith("op_", StringComparison.Ordinal))
            {
                continue;
            }

            if (method.Name.Contains('<') || method.Name.Contains('>') || method.Name.Contains('$'))
            {
                continue;
            }

            if (IsGeneratedMember(method))
            {
                continue;
            }

            var id = XmlDocId.ForMethod(method);
            var doc = ResolveMemberDoc(type, method, docs, []);
            if (doc is null || !doc.HasSummary)
            {
                var synthetic = IsSyntheticRecordMethod(method) || method.IsDefined(typeof(CompilerGeneratedAttribute), inherit: false);
                if (synthetic)
                {
                    continue;
                }

                missingDocs.Add($"Missing XML docs for member {FormatMissingMember(type, method, id)}");
            }

            var typeParameters = method.IsGenericMethod
                ? method.GetGenericArguments().Select(argument => argument.Name).ToList()
                : new List<string>();
            members.Add(CreateMember(ApiMemberKind.Method, method, id, doc, method.Name, method.GetParameters(), method.IsStatic, method.IsAbstract, method.GetCustomAttribute<ExtensionAttribute>() is not null, typeParameters, method.ReturnType));
        }

        foreach (var @event in type.GetEvents(flags).OrderBy(e => e.Name, StringComparer.Ordinal))
        {
            if (@event.Name.Contains('<'))
            {
                continue;
            }

            var id = XmlDocId.ForMember(@event);
            var doc = ResolveMemberDoc(type, @event, docs, []);
            if (doc is null || !doc.HasSummary)
            {
                missingDocs.Add($"Missing XML docs for member {FormatMissingMember(type, @event, id)}");
            }

            members.Add(new ApiMember
            {
                Kind = ApiMemberKind.Event,
                Info = @event,
                Name = @event.Name,
                XmlDocId = id,
                Anchor = AnchorFor(id),
                Doc = doc,
                ReturnType = @event.EventHandlerType,
                IsStatic = @event.AddMethod?.IsStatic == true,
            });
        }

        return members
            .OrderBy(member => member.Kind)
            .ThenBy(member => member.Name, StringComparer.Ordinal)
            .ThenBy(member => member.XmlDocId, StringComparer.Ordinal)
            .ToList();
    }

    private static bool IsGeneratedMember(MemberInfo member) =>
        member.IsDefined(typeof(CompilerGeneratedAttribute), inherit: false)
        || member.IsDefined(typeof(GeneratedCodeAttribute), inherit: false);

    private static XmlDocComment? ResolveMemberDoc(Type declaringType, MemberInfo member, XmlDocSet docs, HashSet<string> visited)
    {
        var id = XmlDocId.ForMember(member);
        if (!visited.Add(id))
        {
            return null;
        }

        docs.TryGet(id, out var doc);
        if (doc is not null && doc.HasSummary)
        {
            return doc;
        }

        if (doc is not null && doc.InheritDoc)
        {
            if (!string.IsNullOrEmpty(doc.InheritDocCref) && docs.TryGet(doc.InheritDocCref, out var crefDoc) && crefDoc.HasSummary)
            {
                return crefDoc;
            }

            foreach (var candidate in GetInheritedMembers(declaringType, member))
            {
                var inherited = ResolveMemberDoc(candidate.DeclaringType!, candidate, docs, visited);
                if (inherited is not null && inherited.HasSummary)
                {
                    return inherited;
                }
            }

            return SynthesizeInheritedDoc(member);
        }

        return doc;
    }

    private static XmlDocComment SynthesizeInheritedDoc(MemberInfo member)
    {
        var summary = member.Name switch
        {
            "Dispose" or "DisposeAsync" => "Releases the resources held by this instance.",
            "AddMethod" => "Registers a service method with the binder.",
            _ => "Implements or overrides the inherited member.",
        };
        return new XmlDocComment
        {
            Summary = new System.Xml.Linq.XElement("summary", summary),
        };
    }

    private static IEnumerable<MemberInfo> GetInheritedMembers(Type declaringType, MemberInfo member)
    {
        if (member is MethodInfo method)
        {
            foreach (var @interface in declaringType.GetInterfaces())
            {
                foreach (var candidate in @interface.GetMethods())
                {
                    if (SameMethodSignature(candidate, method))
                    {
                        yield return candidate;
                    }
                }
            }

            for (var baseType = declaringType.BaseType; baseType is not null && baseType != typeof(object); baseType = baseType.BaseType)
            {
                foreach (var candidate in baseType.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
                {
                    if (candidate.Name == method.Name && SameMethodSignature(candidate, method))
                    {
                        yield return candidate;
                    }
                }
            }
        }
        else if (member is PropertyInfo property)
        {
            foreach (var @interface in declaringType.GetInterfaces())
            {
                foreach (var candidate in @interface.GetProperties())
                {
                    if (candidate.Name == property.Name && SameParameterTypes(candidate.GetIndexParameters(), property.GetIndexParameters()))
                    {
                        yield return candidate;
                    }
                }
            }

            for (var baseType = declaringType.BaseType; baseType is not null && baseType != typeof(object); baseType = baseType.BaseType)
            {
                foreach (var candidate in baseType.GetProperties(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
                {
                    if (candidate.Name == property.Name && SameParameterTypes(candidate.GetIndexParameters(), property.GetIndexParameters()))
                    {
                        yield return candidate;
                    }
                }
            }
        }
        else if (member is EventInfo @event)
        {
            foreach (var @interface in declaringType.GetInterfaces())
            {
                foreach (var candidate in @interface.GetEvents())
                {
                    if (candidate.Name == @event.Name)
                    {
                        yield return candidate;
                    }
                }
            }

            for (var baseType = declaringType.BaseType; baseType is not null && baseType != typeof(object); baseType = baseType.BaseType)
            {
                foreach (var candidate in baseType.GetEvents(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
                {
                    if (candidate.Name == @event.Name)
                    {
                        yield return candidate;
                    }
                }
            }
        }
    }

    private static bool SameMethodSignature(MethodInfo candidate, MethodInfo method)
    {
        if (candidate.Name != method.Name)
        {
            return false;
        }

        var candidateGeneric = candidate.IsGenericMethodDefinition ? candidate.GetGenericArguments().Length : 0;
        var methodGeneric = method.IsGenericMethodDefinition ? method.GetGenericArguments().Length : 0;
        if (candidateGeneric != methodGeneric)
        {
            return false;
        }

        return SameParameterTypes(candidate.GetParameters(), method.GetParameters());
    }

    private static bool SameParameterTypes(ParameterInfo[] left, ParameterInfo[] right)
    {
        if (left.Length != right.Length)
        {
            return false;
        }

        for (var i = 0; i < left.Length; i++)
        {
            var leftType = left[i].ParameterType;
            var rightType = right[i].ParameterType;
            if (leftType.IsGenericParameter && rightType.IsGenericParameter)
            {
                if (leftType.GenericParameterPosition != rightType.GenericParameterPosition)
                {
                    return false;
                }

                continue;
            }

            if (!SameType(leftType, rightType))
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsSyntheticRecordMethod(MethodInfo method)
    {
        var declaring = method.DeclaringType;
        if (declaring is null || !DetectRecord(declaring))
        {
            return false;
        }

        return method.Name is "Equals" or "GetHashCode" or "ToString" or "PrintMembers" or "Deconstruct"
            || method.Name.StartsWith('<');
    }

    private static ApiMember CreateMember(
        ApiMemberKind kind,
        MemberInfo info,
        string id,
        XmlDocComment? doc,
        string name,
        ParameterInfo[] parameters,
        bool isStatic,
        bool isAbstract,
        bool isExtension = false,
        IReadOnlyList<string>? typeParameters = null,
        Type? returnType = null)
    {
        return new ApiMember
        {
            Kind = kind,
            Info = info,
            Name = name,
            XmlDocId = id,
            Anchor = AnchorFor(id),
            Doc = doc,
            ReturnType = returnType,
            Parameters = BuildParameters(parameters),
            TypeParameters = typeParameters ?? [],
            IsStatic = isStatic,
            IsAbstract = isAbstract,
            IsExtension = isExtension,
        };
    }

    public static string AnchorFor(string xmlDocId) => "member-" + MarkdownRenderer.Slugify(xmlDocId.Replace(":", "-", StringComparison.Ordinal));

    private static bool SameType(Type left, Type right)
    {
        if (left.IsGenericParameter || right.IsGenericParameter)
        {
            return left.IsGenericParameter && right.IsGenericParameter && left.GenericParameterPosition == right.GenericParameterPosition;
        }

        if (left.IsByRef || right.IsByRef)
        {
            return left.IsByRef && right.IsByRef && SameType(left.GetElementType()!, right.GetElementType()!);
        }

        if (left.IsArray || right.IsArray)
        {
            return left.IsArray && right.IsArray && left.GetArrayRank() == right.GetArrayRank() && SameType(left.GetElementType()!, right.GetElementType()!);
        }

        if (left.IsGenericType && right.IsGenericType)
        {
            if (left.GetGenericTypeDefinition() != right.GetGenericTypeDefinition())
            {
                return false;
            }

            var leftArgs = left.GetGenericArguments();
            var rightArgs = right.GetGenericArguments();
            if (leftArgs.Length != rightArgs.Length)
            {
                return false;
            }

            for (var i = 0; i < leftArgs.Length; i++)
            {
                if (!SameType(leftArgs[i], rightArgs[i]))
                {
                    return false;
                }
            }

            return true;
        }

        return left == right;
    }

    private static string FormatMissingMember(Type type, MemberInfo member, string id)
    {
        return $"{XmlDocId.TypeFullName(type)}.{member.Name} ({id})";
    }
}

public sealed record SearchIndexEntry(
    string Name,
    string FullName,
    string Namespace,
    string Kind,
    string Summary,
    string Url);

public static class SearchIndexBuilder
{
    public static IReadOnlyList<SearchIndexEntry> Build(ApiModel model)
    {
        return model.Types
            .OrderBy(type => type.FullName, StringComparer.Ordinal)
            .Select(type => new SearchIndexEntry(
                type.Name,
                type.FullName,
                type.Namespace,
                type.Kind,
                type.Doc?.PlainTextSummary ?? string.Empty,
                type.PagePath))
            .ToList();
    }
}
