using System.Text.Json;

namespace Elsie.Caching;

/// <summary>
/// General-purpose application cache: typed get/set with TTL and tags, stampede-safe
/// get-or-create, key removal and tag invalidation. Register the in-memory default with
/// <c>AddElsieCache()</c> or a distributed implementation such as the Redis package.
/// </summary>
public interface IElsieCache
{
    /// <summary>Read a cached value; returns default when absent or expired.</summary>
    Task<T?> GetAsync<T>(string key, CancellationToken cancellationToken = default);

    /// <summary>
    /// Store a value with an optional TTL (defaults to <see cref="ElsieCacheOptions.DefaultTtl"/>)
    /// and optional invalidation tags.
    /// </summary>
    Task SetAsync<T>(
        string key,
        T value,
        TimeSpan? ttl = null,
        IEnumerable<string>? tags = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Return the cached value or create it with <paramref name="factory"/>. Concurrent callers
    /// for the same key run the factory once; other callers wait for the created value.
    /// </summary>
    Task<T?> GetOrCreateAsync<T>(
        string key,
        Func<CancellationToken, Task<T>> factory,
        TimeSpan? ttl = null,
        IEnumerable<string>? tags = null,
        CancellationToken cancellationToken = default);

    /// <summary>Remove one key.</summary>
    Task RemoveAsync(string key, CancellationToken cancellationToken = default);

    /// <summary>Remove every entry that carries <paramref name="tag"/>.</summary>
    Task RemoveByTagAsync(string tag, CancellationToken cancellationToken = default);
}

/// <summary>Options for the in-memory default cache.</summary>
public sealed class ElsieCacheOptions
{
    /// <summary>Maximum number of cached entries (default 10,000).</summary>
    public int MaxEntries { get; set; } = 10_000;

    /// <summary>Maximum total serialized payload bytes (default 64 MiB).</summary>
    public long MaxBytes { get; set; } = 64L * 1024 * 1024;

    /// <summary>TTL used when <c>SetAsync</c>/<c>GetOrCreateAsync</c> omit one (default 5 minutes).</summary>
    public TimeSpan DefaultTtl { get; set; } = TimeSpan.FromMinutes(5);

    /// <summary>How often the background cleanup sweep removes expired entries (default 1 minute).</summary>
    public TimeSpan CleanupInterval { get; set; } = TimeSpan.FromMinutes(1);
}

/// <summary>
/// Thrown when a distributed cache backend cannot complete an operation within its timeout.
/// The operation fails fast with a clear message instead of hanging.
/// </summary>
public class ElsieCacheUnavailableException : Exception
{
    /// <summary>Initializes a new instance of the ElsieCacheUnavailableException class.</summary>
    public ElsieCacheUnavailableException(string message)
        : base(message)
    {
    }

    /// <summary>Initializes a new instance of the ElsieCacheUnavailableException class.</summary>
    public ElsieCacheUnavailableException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}

/// <summary>
/// Thread-safe in-memory <see cref="IElsieCache"/> bounded by entry count and payload bytes,
/// with LRU eviction, tag invalidation and a periodic expired-entry cleanup sweep.
/// </summary>
public sealed class InMemoryElsieCache : IElsieCache, IDisposable
{
    private readonly ElsieCacheOptions _options;
    private readonly TimeProvider _time;
    private readonly int _maxEntries;
    private readonly long _maxBytes;
    private readonly object _gate = new();
    private readonly Dictionary<string, Entry> _entries = new(StringComparer.Ordinal);
    private readonly LinkedList<string> _lru = new();
    private readonly Dictionary<string, HashSet<string>> _tags = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _lockGate = new();
    private readonly Dictionary<string, KeyLock> _keyLocks = new(StringComparer.Ordinal);
    private readonly ITimer _timer;
    private long _totalBytes;

    /// <summary>Create an in-memory cache with the given options.</summary>
    public InMemoryElsieCache(ElsieCacheOptions options)
        : this(options, TimeProvider.System)
    {
    }

    /// <summary>Create an in-memory cache with default options.</summary>
    public InMemoryElsieCache()
        : this(new ElsieCacheOptions(), TimeProvider.System)
    {
    }

    internal InMemoryElsieCache(ElsieCacheOptions options, TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(timeProvider);
        if (options.MaxEntries < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(options), "MaxEntries must be at least 1.");
        }

        if (options.MaxBytes < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(options), "MaxBytes must be at least 1.");
        }

        if (options.DefaultTtl <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(options), "DefaultTtl must be positive.");
        }

        if (options.CleanupInterval <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(options), "CleanupInterval must be positive.");
        }

        _options = options;
        _time = timeProvider;
        _maxEntries = options.MaxEntries;
        _maxBytes = options.MaxBytes;
        _timer = _time.CreateTimer(
            static state =>
            {
                try
                {
                    _ = ((InMemoryElsieCache)state!).SweepExpired();
                }
                catch (ObjectDisposedException)
                {
                }
            },
            this,
            options.CleanupInterval,
            options.CleanupInterval);
    }

    /// <summary>Current entry count (diagnostics/tests).</summary>
    public int Count
    {
        get
        {
            lock (_gate)
            {
                return _entries.Count;
            }
        }
    }

    /// <summary>Current total serialized payload bytes (diagnostics/tests).</summary>
    public long TotalBytes
    {
        get
        {
            lock (_gate)
            {
                return _totalBytes;
            }
        }
    }

    /// <inheritdoc />
    public Task<T?> GetAsync<T>(string key, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(TryGetValue<T>(key, out var value) ? value : default);
    }

    /// <inheritdoc />
    public Task SetAsync<T>(
        string key,
        T value,
        TimeSpan? ttl = null,
        IEnumerable<string>? tags = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        cancellationToken.ThrowIfCancellationRequested();

        var effectiveTtl = ResolveTtl(ttl);
        var bytes = JsonSerializer.SerializeToUtf8Bytes(value, ElsieJson.DefaultOptions);
        var tagSet = NormalizeTags(tags);
        var expiresTicks = _time.GetUtcNow().UtcTicks + effectiveTtl.Ticks;

        lock (_gate)
        {
            RemoveCore(key);
            if (bytes.Length > _maxBytes)
            {
                return Task.CompletedTask;
            }

            var node = _lru.AddFirst(key);
            var entry = new Entry
            {
                Payload = bytes,
                Tags = tagSet,
                ExpiresTicks = expiresTicks,
                Node = node
            };
            _entries[key] = entry;
            _totalBytes += bytes.Length;
            foreach (var tag in tagSet)
            {
                if (!_tags.TryGetValue(tag, out var keys))
                {
                    _tags[tag] = keys = new HashSet<string>(StringComparer.Ordinal);
                }

                keys.Add(key);
            }

            while (_entries.Count > _maxEntries || _totalBytes > _maxBytes)
            {
                var last = _lru.Last;
                if (last is null)
                {
                    break;
                }

                RemoveCore(last.Value);
            }
        }

        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public async Task<T?> GetOrCreateAsync<T>(
        string key,
        Func<CancellationToken, Task<T>> factory,
        TimeSpan? ttl = null,
        IEnumerable<string>? tags = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        ArgumentNullException.ThrowIfNull(factory);
        cancellationToken.ThrowIfCancellationRequested();

        if (TryGetValue<T>(key, out var cached))
        {
            return cached;
        }

        var gate = AcquireKeyLock(key);
        try
        {
            await gate.Semaphore.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                if (TryGetValue<T>(key, out cached))
                {
                    return cached;
                }

                var value = await factory(cancellationToken).ConfigureAwait(false);
                await SetAsync(key, value, ttl, tags, cancellationToken).ConfigureAwait(false);
                return value;
            }
            finally
            {
                gate.Semaphore.Release();
            }
        }
        finally
        {
            ReleaseKeyLock(key, gate);
        }
    }

    /// <inheritdoc />
    public Task RemoveAsync(string key, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            RemoveCore(key);
        }

        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task RemoveByTagAsync(string tag, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tag);
        cancellationToken.ThrowIfCancellationRequested();
        var normalized = tag.Trim();
        lock (_gate)
        {
            if (!_tags.TryGetValue(normalized, out var keys))
            {
                return Task.CompletedTask;
            }

            foreach (var key in keys.ToArray())
            {
                RemoveCore(key);
            }

            _tags.Remove(normalized);
        }

        return Task.CompletedTask;
    }

    /// <summary>Remove expired entries immediately; returns how many were removed (tests/diagnostics).</summary>
    internal int SweepExpired()
    {
        var now = _time.GetUtcNow().UtcTicks;
        lock (_gate)
        {
            var expired = _entries
                .Where(pair => pair.Value.ExpiresTicks <= now)
                .Select(pair => pair.Key)
                .ToArray();
            foreach (var key in expired)
            {
                RemoveCore(key);
            }

            return expired.Length;
        }
    }

    private TimeSpan ResolveTtl(TimeSpan? ttl)
    {
        var effective = ttl ?? _options.DefaultTtl;
        if (effective <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(ttl), "Cache TTL must be positive.");
        }

        return effective;
    }

    private bool TryGetValue<T>(string key, out T? value)
    {
        var now = _time.GetUtcNow().UtcTicks;
        byte[]? payload;
        lock (_gate)
        {
            if (!_entries.TryGetValue(key, out var entry))
            {
                value = default;
                return false;
            }

            if (entry.ExpiresTicks <= now)
            {
                RemoveCore(key);
                value = default;
                return false;
            }

            _lru.Remove(entry.Node);
            _lru.AddFirst(entry.Node);
            payload = entry.Payload;
        }

        try
        {
            value = JsonSerializer.Deserialize<T>(payload, ElsieJson.DefaultOptions);
            return true;
        }
        catch (JsonException)
        {
            lock (_gate)
            {
                RemoveCore(key);
            }

            value = default;
            return false;
        }
    }

    private void RemoveCore(string key)
    {
        if (!_entries.Remove(key, out var entry))
        {
            return;
        }

        _lru.Remove(entry.Node);
        _totalBytes -= entry.Payload.Length;
        foreach (var tag in entry.Tags)
        {
            if (_tags.TryGetValue(tag, out var keys))
            {
                keys.Remove(key);
                if (keys.Count == 0)
                {
                    _tags.Remove(tag);
                }
            }
        }
    }

    private static HashSet<string> NormalizeTags(IEnumerable<string>? tags)
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (tags is null)
        {
            return set;
        }

        foreach (var tag in tags)
        {
            if (!string.IsNullOrWhiteSpace(tag))
            {
                set.Add(tag.Trim());
            }
        }

        return set;
    }

    private KeyLock AcquireKeyLock(string key)
    {
        lock (_lockGate)
        {
            if (!_keyLocks.TryGetValue(key, out var keyLock))
            {
                keyLock = new KeyLock();
                _keyLocks[key] = keyLock;
            }

            keyLock.RefCount++;
            return keyLock;
        }
    }

    private void ReleaseKeyLock(string key, KeyLock keyLock)
    {
        lock (_lockGate)
        {
            keyLock.RefCount--;
            if (keyLock.RefCount == 0)
            {
                _keyLocks.Remove(key);
                keyLock.Semaphore.Dispose();
            }
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _timer.Dispose();
        GC.SuppressFinalize(this);
    }

    private sealed class Entry
    {
        public required byte[] Payload { get; init; }
        public required HashSet<string> Tags { get; init; }
        public required long ExpiresTicks { get; init; }
        public required LinkedListNode<string> Node { get; init; }
    }

    private sealed class KeyLock
    {
        public SemaphoreSlim Semaphore { get; } = new(1, 1);
        public int RefCount;
    }
}
