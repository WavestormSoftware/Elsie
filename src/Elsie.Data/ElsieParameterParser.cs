using System.Collections;
using System.Collections.Concurrent;
using System.Reflection;
using System.Runtime.CompilerServices;

namespace Elsie.Data;

internal static class ElsieParameterParser
{
    private static readonly ConcurrentDictionary<Type, PropertyInfo[]> PropertyCache = new();

    public static IReadOnlyList<KeyValuePair<string, object?>> Parse(object? parameters)
    {
        if (parameters is null)
        {
            return [];
        }

        if (parameters is object?[] array)
        {
            return ParseMany(array);
        }

        if (TryParseDictionary(parameters, out var fromDictionary))
        {
            return fromDictionary;
        }

        if (parameters is ITuple tuple)
        {
            if (tuple.Length == 2 && tuple[0] is string name)
            {
                return [new KeyValuePair<string, object?>(NormalizeName(name), tuple[1])];
            }

            throw new ArgumentException(
                "A single tuple parameter must be a (name, value) pair.",
                nameof(parameters));
        }

        var properties = PropertyCache.GetOrAdd(parameters.GetType(), static type =>
            type.GetProperties(BindingFlags.Instance | BindingFlags.Public)
                .Where(static property => property.CanRead &&
                                          property.GetIndexParameters().Length == 0 &&
                                          property.GetMethod?.IsPublic == true)
                .ToArray());
        if (properties.Length == 0)
        {
            throw new ArgumentException(
                "Parameter object must have public readable properties or be a dictionary, tuple or (name, value) sequence.",
                nameof(parameters));
        }

        var list = new List<KeyValuePair<string, object?>>(properties.Length);
        foreach (var property in properties)
        {
            list.Add(new KeyValuePair<string, object?>(NormalizeName(property.Name), property.GetValue(parameters)));
        }

        return EnsureUnique(list);
    }

    private static IReadOnlyList<KeyValuePair<string, object?>> ParseMany(object?[] items)
    {
        var list = new List<KeyValuePair<string, object?>>();
        foreach (var item in items)
        {
            if (item is null)
            {
                throw new ArgumentException("Parameter entries cannot be null.", nameof(items));
            }

            if (item is KeyValuePair<string, object?> pair)
            {
                list.Add(new KeyValuePair<string, object?>(NormalizeName(pair.Key), pair.Value));
            }
            else if (item is ITuple tuple && tuple.Length == 2 && tuple[0] is string name)
            {
                list.Add(new KeyValuePair<string, object?>(NormalizeName(name), tuple[1]));
            }
            else if (item is object?[] nested)
            {
                list.AddRange(ParseMany(nested));
            }
            else if (TryParseDictionary(item, out var nestedDictionary))
            {
                list.AddRange(nestedDictionary);
            }
            else
            {
                throw new ArgumentException(
                    "Each parameter must be a (name, value) pair, KeyValuePair or parameter object.",
                    nameof(items));
            }
        }

        return EnsureUnique(list);
    }

    private static bool TryParseDictionary(
        object value,
        out IReadOnlyList<KeyValuePair<string, object?>> result)
    {
        if (value is IEnumerable<KeyValuePair<string, object?>> pairs)
        {
            var list = new List<KeyValuePair<string, object?>>();
            foreach (var (name, item) in pairs)
            {
                list.Add(new KeyValuePair<string, object?>(NormalizeName(name), item));
            }

            result = EnsureUnique(list);
            return true;
        }

        if (value is IDictionary nonGeneric)
        {
            var list = new List<KeyValuePair<string, object?>>(nonGeneric.Count);
            foreach (DictionaryEntry entry in nonGeneric)
            {
                if (entry.Key is not string name)
                {
                    throw new ArgumentException("Parameter names must be strings.", nameof(value));
                }

                list.Add(new KeyValuePair<string, object?>(NormalizeName(name), entry.Value));
            }

            result = EnsureUnique(list);
            return true;
        }

        result = [];
        return false;
    }

    private static IReadOnlyList<KeyValuePair<string, object?>> EnsureUnique(
        List<KeyValuePair<string, object?>> list)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, _) in list)
        {
            if (!seen.Add(name))
            {
                throw new ArgumentException($"Duplicate parameter name '{name}'.");
            }
        }

        return list;
    }

    private static string NormalizeName(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new ArgumentException("Parameter names cannot be empty.");
        }

        var trimmed = name.Trim();
        if (trimmed[0] is '@' or ':' or '$')
        {
            trimmed = trimmed[1..];
        }

        if (string.IsNullOrWhiteSpace(trimmed))
        {
            throw new ArgumentException("Parameter names cannot be empty.");
        }

        return trimmed;
    }
}
