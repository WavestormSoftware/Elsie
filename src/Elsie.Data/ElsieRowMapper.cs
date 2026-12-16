using System.Collections.Concurrent;
using System.Data.Common;
using System.Reflection;

namespace Elsie.Data;

internal static class ElsieRowMapper
{
    private static readonly ConcurrentDictionary<Type, TypeMetadata> MetadataCache = new();
    private static readonly ConcurrentDictionary<PlanKey, object> PlanCache = new();

    private static readonly Type[] ValueTupleDefinitions =
    [
        typeof(ValueTuple<>),
        typeof(ValueTuple<,>),
        typeof(ValueTuple<,,>),
        typeof(ValueTuple<,,,>),
        typeof(ValueTuple<,,,,>),
        typeof(ValueTuple<,,,,,>),
        typeof(ValueTuple<,,,,,,>)
    ];

    internal static int MetadataCacheCount => MetadataCache.Count;

    internal static int PlanCacheCount => PlanCache.Count;

    internal sealed class RowPlan<T>
    {
        public required Func<DbDataReader, T> Read { get; init; }
    }

    public static RowPlan<T> GetPlan<T>(DbDataReader reader, ElsieDataOptions options)
    {
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(options);

        var columns = new string[reader.FieldCount];
        for (var i = 0; i < columns.Length; i++)
        {
            columns[i] = reader.GetName(i);
        }

        var prefix = options.ColumnPrefix ?? string.Empty;
        var key = new PlanKey(typeof(T), prefix.ToLowerInvariant(), string.Join('\u001F', columns));
        if (PlanCache.TryGetValue(key, out var cached))
        {
            return (RowPlan<T>)cached;
        }

        var plan = BuildPlan<T>(columns, prefix);
        var stored = PlanCache.GetOrAdd(key, plan);
        return (RowPlan<T>)stored;
    }

    private static RowPlan<T> BuildPlan<T>(string[] columns, string prefix)
    {
        var targetType = typeof(T);
        var metadata = GetMetadata(targetType);

        if (metadata.Kind == TypeKind.Scalar)
        {
            if (columns.Length != 1)
            {
                var column = columns.Length == 0 ? string.Empty : columns[0];
                throw new ElsieDataMappingException(
                    column,
                    targetType,
                    $"Type '{targetType.FullName}' is a scalar value and needs exactly one result column, but the query returned {columns.Length} columns.");
            }

            var scalarColumn = columns[0];
            return new RowPlan<T>
            {
                Read = reader =>
                {
                    var value = reader.IsDBNull(0) ? null : reader.GetValue(0);
                    return (T)ElsieValueConverter.Convert(value, targetType, scalarColumn)!;
                }
            };
        }

        if (metadata.Kind == TypeKind.Tuple)
        {
            var elementTypes = metadata.TupleElementTypes!;
            if (columns.Length != elementTypes.Length)
            {
                var column = columns.Length == 0 ? string.Empty : columns[0];
                throw new ElsieDataMappingException(
                    column,
                    targetType,
                    $"Positional type '{targetType.FullName}' expects {elementTypes.Length} columns in order, but the query returned {columns.Length} columns.");
            }

            var constructor = metadata.TupleConstructor!;
            return new RowPlan<T>
            {
                Read = reader =>
                {
                    var args = new object?[elementTypes.Length];
                    for (var i = 0; i < elementTypes.Length; i++)
                    {
                        var value = reader.IsDBNull(i) ? null : reader.GetValue(i);
                        args[i] = ElsieValueConverter.Convert(value, elementTypes[i], columns[i]);
                    }

                    return (T)constructor.Invoke(args);
                }
            };
        }

        return BuildObjectPlan<T>(metadata, columns, prefix);
    }

    private static RowPlan<T> BuildObjectPlan<T>(TypeMetadata metadata, string[] columns, string prefix)
    {
        var targetType = metadata.Type;
        if (targetType.IsAbstract || targetType.IsInterface || targetType.IsGenericTypeDefinition)
        {
            throw new ElsieDataMappingException(
                columns.Length == 0 ? string.Empty : columns[0],
                targetType,
                $"Type '{targetType.FullName}' cannot be created as a row target. Use a concrete class, record, tuple or scalar type.");
        }

        var normalized = new ColumnBinding[columns.Length];
        var byName = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < columns.Length; i++)
        {
            var name = NormalizeName(StripPrefix(columns[i], prefix));
            if (!byName.TryAdd(name, i))
            {
                throw new ElsieDataMappingException(
                    columns[i],
                    targetType,
                    $"Column '{columns[i]}' maps to duplicate member name '{name}' on type '{targetType.FullName}'. Rename the columns or set ColumnPrefix so each column maps to one member.");
            }

            normalized[i] = new ColumnBinding(i, columns[i], name);
        }

        foreach (var constructor in metadata.Constructors
                     .Where(static ctor => ctor.GetParameters().Length > 0)
                     .OrderByDescending(static ctor => ctor.GetParameters().Length))
        {
            var parameters = constructor.GetParameters();
            var parameterColumns = new int[parameters.Length];
            var allMatched = true;
            for (var i = 0; i < parameters.Length; i++)
            {
                var parameterName = parameters[i].Name;
                if (parameterName is null ||
                    !byName.TryGetValue(NormalizeName(parameterName), out var columnIndex))
                {
                    allMatched = false;
                    break;
                }

                parameterColumns[i] = columnIndex;
            }

            if (!allMatched)
            {
                continue;
            }

            var used = new bool[columns.Length];
            foreach (var index in parameterColumns)
            {
                if (used[index])
                {
                    allMatched = false;
                    break;
                }

                used[index] = true;
            }

            if (!allMatched)
            {
                continue;
            }

            var setters = new List<MemberBinding>();
            for (var i = 0; i < columns.Length; i++)
            {
                if (used[i])
                {
                    continue;
                }

                if (!metadata.WritableMembers.TryGetValue(normalized[i].NormalizedName, out var member))
                {
                    throw MissingMember(normalized[i].OriginalName, targetType, metadata);
                }

                setters.Add(new MemberBinding(member, normalized[i].Ordinal, normalized[i].OriginalName));
            }

            return BuildConstructorPlan<T>(constructor, parameters, parameterColumns, normalized, setters);
        }

        var parameterless = metadata.Constructors.FirstOrDefault(
            static ctor => ctor.GetParameters().Length == 0);
        if (parameterless is not null)
        {
            var setters = new List<MemberBinding>(columns.Length);
            for (var i = 0; i < columns.Length; i++)
            {
                if (!metadata.WritableMembers.TryGetValue(normalized[i].NormalizedName, out var member))
                {
                    throw MissingMember(normalized[i].OriginalName, targetType, metadata);
                }

                setters.Add(new MemberBinding(member, normalized[i].Ordinal, normalized[i].OriginalName));
            }

            return new RowPlan<T>
            {
                Read = reader =>
                {
                    object instance;
                    try
                    {
                        instance = parameterless.Invoke(null)
                            ?? throw new ElsieDataMappingException(
                                columns.Length == 0 ? string.Empty : columns[0],
                                targetType,
                                $"Constructor for '{targetType.FullName}' returned null.");
                    }
                    catch (TargetInvocationException ex) when (ex.InnerException is not null)
                    {
                        throw new ElsieDataMappingException(
                            columns.Length == 0 ? string.Empty : columns[0],
                            targetType,
                            $"Constructor for '{targetType.FullName}' threw: {ex.InnerException.Message}",
                            ex.InnerException);
                    }

                    ApplySetters(instance, reader, setters, targetType);
                    return (T)instance;
                }
            };
        }

        var firstColumn = columns.Length == 0 ? string.Empty : columns[0];
        throw new ElsieDataMappingException(
            firstColumn,
            targetType,
            $"Cannot map result columns ({string.Join(", ", columns)}) to type '{targetType.FullName}': no public constructor matches the columns and no parameterless constructor exists. Available members: {string.Join(", ", metadata.AvailableMemberNames)}.");
    }

    private static RowPlan<T> BuildConstructorPlan<T>(
        ConstructorInfo constructor,
        ParameterInfo[] parameters,
        int[] parameterColumns,
        ColumnBinding[] columns,
        List<MemberBinding> setters)
    {
        var targetType = typeof(T);
        var parameterTypes = new Type[parameters.Length];
        for (var i = 0; i < parameters.Length; i++)
        {
            parameterTypes[i] = parameters[i].ParameterType;
        }

        return new RowPlan<T>
        {
            Read = reader =>
            {
                var args = new object?[parameters.Length];
                for (var i = 0; i < parameters.Length; i++)
                {
                    var binding = columns[parameterColumns[i]];
                    var value = reader.IsDBNull(binding.Ordinal) ? null : reader.GetValue(binding.Ordinal);
                    args[i] = ElsieValueConverter.Convert(value, parameterTypes[i], binding.OriginalName);
                }

                object instance;
                try
                {
                    instance = constructor.Invoke(args)
                        ?? throw new ElsieDataMappingException(
                            columns.Length == 0 ? string.Empty : columns[0].OriginalName,
                            targetType,
                            $"Constructor for '{targetType.FullName}' returned null.");
                }
                catch (TargetInvocationException ex) when (ex.InnerException is not null)
                {
                    throw new ElsieDataMappingException(
                        columns.Length == 0 ? string.Empty : columns[0].OriginalName,
                        targetType,
                        $"Constructor for '{targetType.FullName}' threw: {ex.InnerException.Message}",
                        ex.InnerException);
                }

                ApplySetters(instance, reader, setters, targetType);
                return (T)instance;
            }
        };
    }

    private static void ApplySetters(
        object instance,
        DbDataReader reader,
        List<MemberBinding> setters,
        Type targetType)
    {
        foreach (var binding in setters)
        {
            var value = reader.IsDBNull(binding.ColumnOrdinal) ? null : reader.GetValue(binding.ColumnOrdinal);
            var converted = ElsieValueConverter.Convert(value, binding.Member.MemberType, binding.ColumnName);
            try
            {
                binding.Member.Set(instance, converted);
            }
            catch (Exception ex) when (ex is TargetException or ArgumentException or TargetInvocationException)
            {
                throw new ElsieDataMappingException(
                    binding.ColumnName,
                    targetType,
                    $"Column '{binding.ColumnName}' could not be assigned to member '{binding.Member.Name}' on '{targetType.FullName}'.",
                    ex);
            }
        }
    }

    private static string StripPrefix(string column, string prefix)
    {
        if (prefix.Length > 0 && column.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        {
            return column[prefix.Length..];
        }

        return column;
    }

    private static string NormalizeName(string name) => name.Replace("_", string.Empty, StringComparison.Ordinal);

    private static ElsieDataMappingException MissingMember(
        string column,
        Type targetType,
        TypeMetadata metadata)
    {
        return new ElsieDataMappingException(
            column,
            targetType,
            $"Column '{column}' has no matching member on type '{targetType.FullName}'. Available members: {string.Join(", ", metadata.AvailableMemberNames)}. Set ElsieDataOptions.ColumnPrefix if the column has a table prefix.");
    }

    private static TypeMetadata GetMetadata(Type type) =>
        MetadataCache.GetOrAdd(type, BuildMetadata);

    private static TypeMetadata BuildMetadata(Type type)
    {
        if (IsScalar(type))
        {
            return new TypeMetadata
            {
                Type = type,
                Kind = TypeKind.Scalar,
                Constructors = [],
                WritableMembers = new Dictionary<string, MemberAccessor>(StringComparer.OrdinalIgnoreCase),
                AvailableMemberNames = []
            };
        }

        if (TryGetTuple(type, out var elementTypes, out var tupleConstructor))
        {
            return new TypeMetadata
            {
                Type = type,
                Kind = TypeKind.Tuple,
                TupleElementTypes = elementTypes,
                TupleConstructor = tupleConstructor,
                Constructors = [],
                WritableMembers = new Dictionary<string, MemberAccessor>(StringComparer.OrdinalIgnoreCase),
                AvailableMemberNames = []
            };
        }

        var constructors = type.GetConstructors(BindingFlags.Instance | BindingFlags.Public);
        var writable = new Dictionary<string, MemberAccessor>(StringComparer.OrdinalIgnoreCase);
        var available = new HashSet<string>(StringComparer.Ordinal);

        foreach (var property in type.GetProperties(BindingFlags.Instance | BindingFlags.Public))
        {
            if (property.GetIndexParameters().Length > 0 || !property.CanRead)
            {
                continue;
            }

            available.Add(property.Name);
            if (property.SetMethod?.IsPublic == true && property.CanWrite)
            {
                writable[NormalizeName(property.Name)] = MemberAccessor.ForProperty(property);
            }
        }

        foreach (var field in type.GetFields(BindingFlags.Instance | BindingFlags.Public))
        {
            available.Add(field.Name);
            if (!field.IsInitOnly && !field.IsLiteral)
            {
                writable[NormalizeName(field.Name)] = MemberAccessor.ForField(field);
            }
        }

        foreach (var constructor in constructors)
        {
            foreach (var parameter in constructor.GetParameters())
            {
                if (parameter.Name is not null)
                {
                    available.Add(parameter.Name);
                }
            }
        }

        return new TypeMetadata
        {
            Type = type,
            Kind = TypeKind.Object,
            Constructors = constructors,
            WritableMembers = writable,
            AvailableMemberNames = available.OrderBy(static name => name, StringComparer.Ordinal).ToArray()
        };
    }

    private static bool TryGetTuple(Type type, out Type[] elementTypes, out ConstructorInfo? constructor)
    {
        if (type.IsGenericType && !type.IsGenericTypeDefinition)
        {
            var definition = type.GetGenericTypeDefinition();
            if (Array.IndexOf(ValueTupleDefinitions, definition) >= 0)
            {
                elementTypes = type.GetGenericArguments();
                constructor = type.GetConstructor(elementTypes);
                return constructor is not null;
            }
        }

        elementTypes = [];
        constructor = null;
        return false;
    }

    private static bool IsScalar(Type type)
    {
        var underlying = Nullable.GetUnderlyingType(type) ?? type;
        return underlying.IsPrimitive
            || underlying.IsEnum
            || underlying == typeof(string)
            || underlying == typeof(decimal)
            || underlying == typeof(DateTime)
            || underlying == typeof(DateTimeOffset)
            || underlying == typeof(DateOnly)
            || underlying == typeof(TimeOnly)
            || underlying == typeof(TimeSpan)
            || underlying == typeof(Guid)
            || underlying == typeof(byte[])
            || underlying == typeof(object);
    }

    private enum TypeKind
    {
        Scalar,
        Tuple,
        Object
    }

    private sealed record PlanKey(Type TargetType, string Prefix, string Columns);

    private sealed record ColumnBinding(int Ordinal, string OriginalName, string NormalizedName);

    private sealed record MemberBinding(MemberAccessor Member, int ColumnOrdinal, string ColumnName);

    private sealed class TypeMetadata
    {
        public required Type Type { get; init; }
        public required TypeKind Kind { get; init; }
        public required ConstructorInfo[] Constructors { get; init; }
        public required Dictionary<string, MemberAccessor> WritableMembers { get; init; }
        public required string[] AvailableMemberNames { get; init; }
        public Type[]? TupleElementTypes { get; init; }
        public ConstructorInfo? TupleConstructor { get; init; }
    }

    private sealed class MemberAccessor
    {
        private readonly PropertyInfo? _property;
        private readonly FieldInfo? _field;

        private MemberAccessor(PropertyInfo property)
        {
            _property = property;
            Name = property.Name;
            MemberType = property.PropertyType;
        }

        private MemberAccessor(FieldInfo field)
        {
            _field = field;
            Name = field.Name;
            MemberType = field.FieldType;
        }

        public string Name { get; }

        public Type MemberType { get; }

        public static MemberAccessor ForProperty(PropertyInfo property) => new(property);

        public static MemberAccessor ForField(FieldInfo field) => new(field);

        public void Set(object instance, object? value)
        {
            if (_property is not null)
            {
                _property.SetValue(instance, value);
            }
            else
            {
                _field!.SetValue(instance, value);
            }
        }
    }
}
