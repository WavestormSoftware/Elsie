using Elsie.Extensions.Redis;
using StackExchange.Redis;

namespace Elsie.Redis.Tests;

internal sealed class ManualTimeProvider : TimeProvider
{
    private DateTimeOffset _now;

    public ManualTimeProvider(DateTimeOffset now) => _now = now;

    public override DateTimeOffset GetUtcNow() => _now;

    public void Advance(TimeSpan by) => _now += by;
}

/// <summary>
/// In-memory fake for the internal Redis execution seam used by <see cref="RedisElsieCache"/>
/// and <see cref="RedisOutputCacheStore"/>; no live Redis server is required.
/// </summary>
internal sealed class FakeRedisElsieExecutor : IRedisElsieExecutor
{
    private readonly object _gate = new();
    private readonly Dictionary<string, Entry> _entries = new(StringComparer.Ordinal);
    private readonly Dictionary<string, HashSet<string>> _tags = new(StringComparer.Ordinal);
    private readonly TimeProvider _time;

    public FakeRedisElsieExecutor(TimeProvider? time = null) => _time = time ?? TimeProvider.System;

    public bool Hanging { get; set; }

    public Exception? Error { get; set; }

    public Dictionary<string, TimeSpan> Ttls { get; } = new(StringComparer.Ordinal);

    public HashSet<string> TagSetKeys { get; } = new(StringComparer.Ordinal);

    public IReadOnlyCollection<string> EntryKeys
    {
        get
        {
            lock (_gate)
            {
                PruneExpired();
                return _entries.Keys.ToArray();
            }
        }
    }

    public Task<byte[]?> GetAsync(string key) => Gate(() =>
    {
        PruneExpired();
        return _entries.TryGetValue(key, out var entry) ? entry.Payload.ToArray() : null;
    });

    public Task SetWithTagsAsync(string key, byte[] value, TimeSpan ttl, string[] tagKeys) => Gate(() =>
    {
        _entries[key] = new Entry(value.ToArray(), _time.GetUtcNow() + ttl);
        Ttls[key] = ttl;
        foreach (var tagKey in tagKeys)
        {
            TagSetKeys.Add(tagKey);
            if (!_tags.TryGetValue(tagKey, out var members))
            {
                _tags[tagKey] = members = new HashSet<string>(StringComparer.Ordinal);
            }

            members.Add(key);
        }

        return true;
    });

    public Task<bool> SetIfNotExistsAsync(string key, byte[] value, TimeSpan ttl) => Gate(() =>
    {
        PruneExpired();
        if (_entries.ContainsKey(key))
        {
            return false;
        }

        _entries[key] = new Entry(value.ToArray(), _time.GetUtcNow() + ttl);
        Ttls[key] = ttl;
        return true;
    });

    public Task<bool> DeleteAsync(string key) => Gate(() => _entries.Remove(key));

    public Task<bool> DeleteIfValueMatchesAsync(string key, byte[] expected) => Gate(() =>
    {
        PruneExpired();
        if (!_entries.TryGetValue(key, out var entry) ||
            !entry.Payload.AsSpan().SequenceEqual(expected))
        {
            return false;
        }

        _entries.Remove(key);
        return true;
    });

    public Task<long> DeleteByTagAsync(string tagKey) => Gate(() =>
    {
        if (!_tags.Remove(tagKey, out var members))
        {
            return 0L;
        }

        long removed = 0;
        foreach (var member in members)
        {
            if (_entries.Remove(member))
            {
                removed++;
            }
        }

        return removed;
    });

    private Task<T> Gate<T>(Func<T> action)
    {
        if (Hanging)
        {
            return Task.Delay(Timeout.InfiniteTimeSpan).ContinueWith(
                _ => default(T)!,
                TaskScheduler.Default);
        }

        if (Error is not null)
        {
            return Task.FromException<T>(Error);
        }

        lock (_gate)
        {
            return Task.FromResult(action());
        }
    }

    private void PruneExpired()
    {
        var now = _time.GetUtcNow();
        var expired = _entries
            .Where(pair => pair.Value.ExpiresAt <= now)
            .Select(pair => pair.Key)
            .ToArray();
        foreach (var key in expired)
        {
            _entries.Remove(key);
        }
    }

    private sealed record Entry(byte[] Payload, DateTimeOffset ExpiresAt);
}
