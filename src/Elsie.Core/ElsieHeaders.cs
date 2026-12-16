using System.Collections;
using System.Diagnostics.CodeAnalysis;

namespace Elsie;

/// <summary>
/// Multi-value HTTP header bag with Set (replace) / Add (append) semantics.
/// Indexer get returns the first value; set replaces all values for that name.
/// </summary>
public sealed class ElsieHeaders : IEnumerable<KeyValuePair<string, IReadOnlyList<string>>>
{
    private struct Entry
    {
        public string Name;
        public string Value;
        public string[]? Additional;
    }

    private Entry[]? _entries;
    private int _count;

    /// <summary>Gets the number of items.</summary>
    public int Count => _count;

    /// <summary>First value for <paramref name="name"/>, or null when absent.</summary>
    public string? this[string name]
    {
        get
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(name);
            var index = Find(name);
            return index >= 0 ? _entries![index].Value : null;
        }
        set
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(name);
            if (value is null)
            {
                Remove(name);
                return;
            }

            Set(name, value);
        }
    }

    /// <summary>Replace all values for <paramref name="name"/> with a single value.</summary>
    public void Set(string name, string value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(value);
        ValidateHeader(name, value);
        SetCore(name, value, additional: null);
    }

    /// <summary>Replace all values for <paramref name="name"/>.</summary>
    public void Set(string name, IEnumerable<string> values)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(values);
        var array = values.Select(v => v ?? string.Empty).ToArray();
        if (array.Length == 0)
        {
            RemoveCore(name);
            return;
        }

        foreach (var v in array)
        {
            ValidateHeader(name, v);
        }

        SetCoreArray(name, array);
    }

    /// <summary>Append a value for <paramref name="name"/>.</summary>
    public void Add(string name, string value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(value);
        ValidateHeader(name, value);
        var index = Find(name);
        if (index < 0)
        {
            AddEntry(name, value, additional: null);
            return;
        }

        ref var entry = ref _entries![index];
        if (entry.Additional is null)
        {
            entry.Additional = new[] { entry.Value, value };
            return;
        }

        var next = new string[entry.Additional.Length + 1];
        entry.Additional.CopyTo(next, 0);
        next[^1] = value;
        entry.Additional = next;
    }

    private static void ValidateHeader(string name, string value)
    {
        if (ContainsCtl(name))
        {
            throw new ElsieHeaderValidationException(
                "Header name contains invalid control characters.",
                nameof(name));
        }

        if (ContainsCtl(value))
        {
            throw new ElsieHeaderValidationException(
                "Header value contains invalid control characters.",
                nameof(value));
        }
    }

    private static bool ContainsCtl(string s)
    {
        foreach (var c in s)
        {
            if (c is '\r' or '\n' or '\0')
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Contains.</summary>
    public bool Contains(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        return Find(name) >= 0;
    }

    /// <summary>Tries to get values.</summary>
    public bool TryGetValues(string name, [NotNullWhen(true)] out IReadOnlyList<string>? values)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        var index = Find(name);
        if (index >= 0)
        {
            var entry = _entries![index];
            values = entry.Additional ?? new[] { entry.Value };
            return true;
        }

        values = null;
        return false;
    }

    /// <summary>Gets values.</summary>
    public IReadOnlyList<string> GetValues(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        var index = Find(name);
        if (index < 0)
        {
            return Array.Empty<string>();
        }

        var entry = _entries![index];
        return entry.Additional ?? new[] { entry.Value };
    }

    /// <summary>Removes .</summary>
    public bool Remove(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        return RemoveCore(name);
    }

    private bool RemoveCore(string name)
    {
        var index = Find(name);
        if (index < 0)
        {
            return false;
        }

        var entries = _entries!;
        var move = _count - index - 1;
        if (move > 0)
        {
            Array.Copy(entries, index + 1, entries, index, move);
        }

        _count--;
        entries[_count] = default;
        return true;
    }

    /// <summary>Clears .</summary>
    public void Clear()
    {
        if (_entries is not null)
        {
            Array.Clear(_entries, 0, _count);
        }

        _count = 0;
    }

    /// <summary>Copy entries from another bag (Set semantics per key).</summary>
    public void SetAll(ElsieHeaders other)
    {
        ArgumentNullException.ThrowIfNull(other);
        for (var i = 0; i < other._count; i++)
        {
            var entry = other._entries![i];
            SetCore(entry.Name, entry.Value, entry.Additional);
        }
    }

    /// <summary>Merge another bag: existing keys are replaced (Set), matching result-over-hook bake order when applied last.</summary>
    public void MergeFrom(ElsieHeaders other)
    {
        ArgumentNullException.ThrowIfNull(other);
        for (var i = 0; i < other._count; i++)
        {
            var entry = other._entries![i];
            SetCore(entry.Name, entry.Value, entry.Additional);
        }
    }

    /// <summary>Snapshot as a new independent bag.</summary>
    public ElsieHeaders Clone()
    {
        var clone = new ElsieHeaders();
        if (_entries is null || _count == 0)
        {
            return clone;
        }

        clone._entries = new Entry[_count];
        Array.Copy(_entries, clone._entries, _count);
        clone._count = _count;
        return clone;
    }

    /// <summary>Internal allocation-free access for the HTTP writers.</summary>
    internal int EntryCount => _count;

    internal string EntryName(int index) => _entries![index].Name;

    internal int EntryValueCount(int index)
    {
        var entry = _entries![index];
        return entry.Additional?.Length ?? 1;
    }

    internal string EntryValue(int index, int valueIndex)
    {
        var entry = _entries![index];
        return entry.Additional is null ? entry.Value : entry.Additional[valueIndex];
    }

    private void SetCore(string name, string value, string[]? additional)
    {
        var index = Find(name);
        if (index >= 0)
        {
            _entries![index].Value = value;
            _entries[index].Additional = additional;
            return;
        }

        AddEntry(name, value, additional);
    }

    private void SetCoreArray(string name, string[] array)
    {
        if (array.Length == 1)
        {
            SetCore(name, array[0], additional: null);
            return;
        }

        SetCore(name, array[0], array);
    }

    private void AddEntry(string name, string value, string[]? additional)
    {
        if (_entries is null)
        {
            _entries = new Entry[4];
        }
        else if (_count == _entries.Length)
        {
            Array.Resize(ref _entries, _count * 2);
        }

        _entries[_count++] = new Entry { Name = name, Value = value, Additional = additional };
    }

    private int Find(string name)
    {
        if (_entries is null)
        {
            return -1;
        }

        for (var i = 0; i < _count; i++)
        {
            if (string.Equals(_entries[i].Name, name, StringComparison.OrdinalIgnoreCase))
            {
                return i;
            }
        }

        return -1;
    }

    /// <summary>Gets enumerator.</summary>
    public IEnumerator<KeyValuePair<string, IReadOnlyList<string>>> GetEnumerator()
    {
        if (_entries is null)
        {
            yield break;
        }

        for (var i = 0; i < _count; i++)
        {
            var entry = _entries[i];
            IReadOnlyList<string> values = entry.Additional ?? new[] { entry.Value };
            yield return new KeyValuePair<string, IReadOnlyList<string>>(entry.Name, values);
        }
    }

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}
