namespace Elsie.Middleware;

/// <summary>
/// Output-cache policy attached to an endpoint with <c>WithOutputCache(...)</c>. Controls how
/// long responses are cached, which query parameters and request headers are part of the cache
/// variant key (Vary), and which invalidation tags the entry carries.
/// </summary>
public sealed class ElsieOutputCachePolicy
{
    /// <summary>How long a cached response stays valid (default one minute).</summary>
    public TimeSpan Duration { get; set; } = TimeSpan.FromMinutes(1);

    /// <summary>Query parameter names that split the cache into variants.</summary>
    public List<string> QueryKeys { get; } = [];

    /// <summary>Request header names that split the cache into variants.</summary>
    public List<string> Headers { get; } = [];

    /// <summary>Tags stored with entries for invalidation with <see cref="IOutputCacheStore.RemoveByTagAsync"/>.</summary>
    public List<string> Tags { get; } = [];

    /// <summary>Vary the cache key by query parameter values.</summary>
    public ElsieOutputCachePolicy VaryByQuery(params string[] keys)
    {
        AddDistinct(QueryKeys, keys);
        return this;
    }

    /// <summary>Vary the cache key by request header values (for example <c>Accept-Language</c>).</summary>
    public ElsieOutputCachePolicy VaryByHeader(params string[] names)
    {
        AddDistinct(Headers, names);
        return this;
    }

    /// <summary>Attach invalidation tags to every response cached under this policy.</summary>
    public ElsieOutputCachePolicy Tag(params string[] tags)
    {
        AddDistinct(Tags, tags);
        return this;
    }

    private static void AddDistinct(List<string> target, IEnumerable<string>? values)
    {
        foreach (var value in values ?? [])
        {
            if (!string.IsNullOrWhiteSpace(value) && !target.Contains(value, StringComparer.OrdinalIgnoreCase))
            {
                target.Add(value);
            }
        }
    }
}

/// <summary>Additional output-cache invalidation tags attached with <c>WithOutputCacheTag(...)</c>.</summary>
public sealed class ElsieOutputCacheTagMetadata
{
    /// <summary>Initializes a new instance of the ElsieOutputCacheTagMetadata class.</summary>
    public ElsieOutputCacheTagMetadata(string tag)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tag);
        Tag = tag;
    }

    /// <summary>Gets the tag.</summary>
    public string Tag { get; }
}

/// <summary>A cached response stored by <see cref="IOutputCacheStore"/>.</summary>
public sealed class ElsieOutputCacheEntry
{
    /// <summary>Response status code.</summary>
    public int StatusCode { get; init; } = 200;

    /// <summary>Response content type.</summary>
    public string? ContentType { get; init; }

    /// <summary>Buffered response body.</summary>
    public byte[] Body { get; init; } = [];

    /// <summary>Response headers (name → values). <c>Content-Length</c> is recomputed on replay.</summary>
    public IReadOnlyDictionary<string, IReadOnlyList<string>> Headers { get; init; } =
        new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase);

    /// <summary>Invalidation tags attached to the entry.</summary>
    public IReadOnlyList<string> Tags { get; init; } = [];

    /// <summary>When the entry was stored (UTC).</summary>
    public DateTimeOffset StoredAt { get; init; } = DateTimeOffset.UtcNow;

    internal static ElsieOutputCacheEntry FromResult(
        ElsieResult result,
        IReadOnlyList<string> tags,
        DateTimeOffset storedAt)
    {
        var headers = new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, values) in result.Headers)
        {
            if (name.Equals("Content-Length", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            headers[name] = values.ToArray();
        }

        return new ElsieOutputCacheEntry
        {
            StatusCode = result.StatusCode,
            ContentType = result.ContentType,
            Body = result.Body!.Value.ToArray(),
            Headers = headers,
            Tags = tags,
            StoredAt = storedAt
        };
    }

    internal ElsieResult ToResult()
    {
        var result = ElsieResult.Bytes(Body, ContentType ?? "application/octet-stream", StatusCode);
        foreach (var (name, values) in Headers)
        {
            for (var i = 0; i < values.Count; i++)
            {
                result = i == 0 ? result.WithHeader(name, values[i]) : result.WithAddedHeader(name, values[i]);
            }
        }

        return result;
    }
}

/// <summary>
/// Storage for the output cache middleware. The default registration is the bounded in-memory
/// LRU <see cref="InMemoryOutputCacheStore"/>; register your own singleton before (or in place
/// of) <c>AddOutputCaching</c> to share cached responses across nodes.
/// </summary>
public interface IOutputCacheStore
{
    /// <summary>Read an entry by key, or null on a miss.</summary>
    Task<ElsieOutputCacheEntry?> GetAsync(string key, CancellationToken cancellationToken = default);

    /// <summary>Store (or replace) an entry for a key.</summary>
    Task SetAsync(string key, ElsieOutputCacheEntry entry, CancellationToken cancellationToken = default);

    /// <summary>
    /// Store (or replace) an entry with an explicit expiry matching the endpoint policy duration.
    /// Distributed stores should honor <paramref name="ttl"/>; the default calls
    /// <see cref="SetAsync(string, ElsieOutputCacheEntry, CancellationToken)"/>.
    /// </summary>
    Task SetWithTtlAsync(string key, ElsieOutputCacheEntry entry, TimeSpan ttl, CancellationToken cancellationToken = default) =>
        SetAsync(key, entry, cancellationToken);

    /// <summary>Remove one key.</summary>
    Task RemoveAsync(string key, CancellationToken cancellationToken = default);

    /// <summary>Remove every entry that carries <paramref name="tag"/>.</summary>
    Task RemoveByTagAsync(string tag, CancellationToken cancellationToken = default);
}

/// <summary>
/// Thread-safe in-memory LRU output-cache store bounded by entry count and total body bytes
/// (<see cref="ElsieOutputCachingOptions.MaxEntries"/> / <see cref="ElsieOutputCachingOptions.MaxCacheBytes"/>),
/// with tag invalidation.
/// </summary>
public sealed class InMemoryOutputCacheStore : IOutputCacheStore
{
    private readonly int _maxEntries;
    private readonly long _maxBytes;
    private readonly object _gate = new();
    private readonly Dictionary<string, LinkedListNode<KeyValuePair<string, ElsieOutputCacheEntry>>> _map = new(StringComparer.Ordinal);
    private readonly LinkedList<KeyValuePair<string, ElsieOutputCacheEntry>> _lru = new();
    private readonly Dictionary<string, HashSet<string>> _tags = new(StringComparer.OrdinalIgnoreCase);
    private long _totalBytes;

    /// <summary>Create a store bounded by <paramref name="options"/>.</summary>
    public InMemoryOutputCacheStore(ElsieOutputCachingOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        _maxEntries = Math.Max(1, options.MaxEntries);
        _maxBytes = Math.Max(1, options.MaxCacheBytes);
    }

    /// <summary>Current entry count (for tests/diagnostics).</summary>
    public int Count
    {
        get
        {
            lock (_gate)
            {
                return _map.Count;
            }
        }
    }

    /// <inheritdoc />
    public Task<ElsieOutputCacheEntry?> GetAsync(string key, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            if (_map.TryGetValue(key, out var node))
            {
                _lru.Remove(node);
                _lru.AddFirst(node);
                return Task.FromResult<ElsieOutputCacheEntry?>(node.Value.Value);
            }

            return Task.FromResult<ElsieOutputCacheEntry?>(null);
        }
    }

    /// <inheritdoc />
    public Task SetAsync(string key, ElsieOutputCacheEntry entry, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entry);
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            RemoveCore(key);
            var node = _lru.AddFirst(new KeyValuePair<string, ElsieOutputCacheEntry>(key, entry));
            _map[key] = node;
            _totalBytes += entry.Body.Length;
            foreach (var tag in entry.Tags)
            {
                if (!_tags.TryGetValue(tag, out var keys))
                {
                    _tags[tag] = keys = new HashSet<string>(StringComparer.Ordinal);
                }

                keys.Add(key);
            }

            while (_map.Count > _maxEntries || _totalBytes > _maxBytes)
            {
                var last = _lru.Last;
                if (last is null)
                {
                    break;
                }

                RemoveCore(last.Value.Key);
            }
        }

        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task RemoveAsync(string key, CancellationToken cancellationToken = default)
    {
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
        lock (_gate)
        {
            if (!_tags.TryGetValue(tag, out var keys))
            {
                return Task.CompletedTask;
            }

            foreach (var key in keys.ToArray())
            {
                RemoveCore(key);
            }

            _tags.Remove(tag);
        }

        return Task.CompletedTask;
    }

    private void RemoveCore(string key)
    {
        if (!_map.TryGetValue(key, out var existing))
        {
            return;
        }

        _lru.Remove(existing);
        _map.Remove(key);
        var entry = existing.Value.Value;
        _totalBytes -= entry.Body.Length;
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
}
