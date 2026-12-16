using System.Collections;

namespace Elsie.Web.Http;

/// <summary>
/// Compact header storage for one parsed HTTP/1.1 request: a flat [name, value, ...] array.
/// Implements the public dictionary view only when a caller asks for it; the hot lookups
/// (GetHeader, framing checks) scan the flat array without building dictionaries or lists.
/// </summary>
internal sealed class ParsedHeaderCollection : IReadOnlyDictionary<string, IReadOnlyList<string>>, IElsieHeaderSource
{
    private string[] _items = new string[8];
    private int _count;

    /// <summary>Add a header line; duplicate names are kept as separate flat entries.</summary>
    public void Add(string name, string value)
    {
        var required = (_count + 1) * 2;
        if (required > _items.Length)
        {
            Array.Resize(ref _items, Math.Max(required, _items.Length * 2));
        }

        _items[required - 2] = name;
        _items[required - 1] = value;
        _count++;
    }

    public int CountOf(string name)
    {
        var count = 0;
        for (var i = 0; i < _count; i++)
        {
            if (string.Equals(_items[i * 2], name, StringComparison.OrdinalIgnoreCase))
            {
                count++;
            }
        }

        return count;
    }

    public bool TryGetFirst(string name, out string? value)
    {
        for (var i = 0; i < _count; i++)
        {
            if (string.Equals(_items[i * 2], name, StringComparison.OrdinalIgnoreCase))
            {
                value = _items[i * 2 + 1];
                return true;
            }
        }

        value = null;
        return false;
    }

    public IReadOnlyList<string> GetValues(string name)
    {
        string[]? values = null;
        var found = 0;
        for (var i = 0; i < _count; i++)
        {
            if (!string.Equals(_items[i * 2], name, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (values is null)
            {
                values = new string[1];
            }
            else
            {
                Array.Resize(ref values, found + 1);
            }

            values[found++] = _items[i * 2 + 1];
        }

        return values ?? Array.Empty<string>();
    }

    public IReadOnlyList<string> this[string key]
    {
        get
        {
            var values = GetValues(key);
            if (values.Count == 0)
            {
                throw new KeyNotFoundException($"Header '{key}' was not present.");
            }

            return values;
        }
    }

    public IEnumerable<string> Keys
    {
        get
        {
            for (var i = 0; i < _count; i++)
            {
                var name = _items[i * 2];
                var first = true;
                for (var j = 0; j < i; j++)
                {
                    if (string.Equals(_items[j * 2], name, StringComparison.OrdinalIgnoreCase))
                    {
                        first = false;
                        break;
                    }
                }

                if (first)
                {
                    yield return name;
                }
            }
        }
    }

    public IEnumerable<IReadOnlyList<string>> Values
    {
        get
        {
            for (var i = 0; i < _count; i++)
            {
                var name = _items[i * 2];
                var first = true;
                for (var j = 0; j < i; j++)
                {
                    if (string.Equals(_items[j * 2], name, StringComparison.OrdinalIgnoreCase))
                    {
                        first = false;
                        break;
                    }
                }

                if (first)
                {
                    yield return GetValues(name);
                }
            }
        }
    }

    public int Count
    {
        get
        {
            var unique = 0;
            for (var i = 0; i < _count; i++)
            {
                var name = _items[i * 2];
                var first = true;
                for (var j = 0; j < i; j++)
                {
                    if (string.Equals(_items[j * 2], name, StringComparison.OrdinalIgnoreCase))
                    {
                        first = false;
                        break;
                    }
                }

                if (first)
                {
                    unique++;
                }
            }

            return unique;
        }
    }

    public bool ContainsKey(string key) => CountOf(key) > 0;

    public bool TryGetValue(string key, out IReadOnlyList<string> value)
    {
        value = GetValues(key);
        return value.Count > 0;
    }

    public IEnumerator<KeyValuePair<string, IReadOnlyList<string>>> GetEnumerator()
    {
        for (var i = 0; i < _count; i++)
        {
            var name = _items[i * 2];
            var first = true;
            for (var j = 0; j < i; j++)
            {
                if (string.Equals(_items[j * 2], name, StringComparison.OrdinalIgnoreCase))
                {
                    first = false;
                    break;
                }
            }

            if (first)
            {
                yield return new KeyValuePair<string, IReadOnlyList<string>>(name, GetValues(name));
            }
        }
    }

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}
