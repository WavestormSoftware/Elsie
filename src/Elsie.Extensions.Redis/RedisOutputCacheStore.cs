using System.Text.Json;
using Elsie.Caching;
using Elsie.Middleware;
using Microsoft.Extensions.Logging;
using StackExchange.Redis;

namespace Elsie.Extensions.Redis;

/// <summary>
/// Redis-backed <see cref="IOutputCacheStore"/> for sharing cached responses across servers.
/// Stores entries with the endpoint's TTL, supports tag invalidation and honors the configured
/// timeout/fallback behavior.
/// </summary>
public sealed class RedisOutputCacheStore : IOutputCacheStore, IDisposable, IAsyncDisposable
{
    private readonly RedisElsieOperations _operations;
    private readonly IConnectionMultiplexer? _ownedConnection;
    private readonly IOutputCacheStore? _fallback;
    private readonly bool _ownsFallback;

    /// <summary>Create a store over an existing multiplexer (caller keeps ownership).</summary>
    public RedisOutputCacheStore(
        IConnectionMultiplexer connection,
        RedisElsieOptions? options = null,
        ILogger? logger = null)
        : this(
            connection ?? throw new ArgumentNullException(nameof(connection)),
            options,
            logger,
            ownsConnection: false)
    {
    }

    private RedisOutputCacheStore(
        IConnectionMultiplexer connection,
        RedisElsieOptions? options,
        ILogger? logger,
        bool ownsConnection)
        : this(new MultiplexerElsieExecutor(connection), options, logger)
    {
        _ownedConnection = ownsConnection ? connection : null;
    }

    /// <summary>Test seam constructor (no live Redis required).</summary>
    internal RedisOutputCacheStore(
        IRedisElsieExecutor executor,
        RedisElsieOptions? options = null,
        ILogger? logger = null)
    {
        _operations = new RedisElsieOperations(executor, options, logger);
        ValidateOptions();
        _fallback = _operations.Options.OutputCacheFallback
            ?? (_operations.Options.UseInMemoryFallback
                ? new InMemoryOutputCacheStore(new ElsieOutputCachingOptions())
                : null);
        _ownsFallback = _operations.Options.OutputCacheFallback is null && _operations.Options.UseInMemoryFallback;
    }

    /// <summary>Connect a new owned multiplexer from a connection string.</summary>
    public static async Task<RedisOutputCacheStore> ConnectAsync(
        string connectionString,
        RedisElsieOptions? options = null,
        ILogger? logger = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
        var connection = await ConnectionMultiplexer.ConnectAsync(connectionString).ConfigureAwait(false);
        return new RedisOutputCacheStore(connection, options, logger, ownsConnection: true);
    }

    /// <summary>Redis key for an output-cache key (includes the configured prefix).</summary>
    public string KeyFor(string key) => _operations.Options.OutputCachePrefix + key;

    /// <inheritdoc />
    public Task<ElsieOutputCacheEntry?> GetAsync(string key, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        return RunWithFallbackAsync(
            async () =>
            {
                var bytes = await _operations.ExecuteAsync(
                    () => _operations.Executor.GetAsync(KeyFor(key)),
                    cancellationToken).ConfigureAwait(false);
                return bytes is null ? null : DeserializeEntry(bytes);
            },
            fallback => fallback.GetAsync(key, cancellationToken),
            cancellationToken);
    }

    /// <inheritdoc />
    public Task SetAsync(string key, ElsieOutputCacheEntry entry, CancellationToken cancellationToken = default) =>
        SetWithTtlAsync(key, entry, _operations.Options.DefaultOutputCacheTtl, cancellationToken);

    /// <inheritdoc />
    public Task SetWithTtlAsync(
        string key,
        ElsieOutputCacheEntry entry,
        TimeSpan ttl,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        ArgumentNullException.ThrowIfNull(entry);
        if (ttl <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(ttl), "Output cache TTL must be positive.");
        }

        var bytes = SerializeEntry(entry);
        var tagKeys = entry.Tags
            .Where(static tag => !string.IsNullOrWhiteSpace(tag))
            .Select(static tag => tag.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(TagKeyFor)
            .ToArray();

        return RunWithFallbackAsync(
            async () =>
            {
                await _operations.ExecuteAsync(
                    () => _operations.Executor.SetWithTagsAsync(KeyFor(key), bytes, ttl, tagKeys),
                    cancellationToken).ConfigureAwait(false);
                await MirrorAsync(
                    () => _fallback!.SetWithTtlAsync(key, entry, ttl, cancellationToken)).ConfigureAwait(false);
                return true;
            },
            async fallback =>
            {
                await fallback.SetWithTtlAsync(key, entry, ttl, cancellationToken).ConfigureAwait(false);
                return true;
            },
            cancellationToken);
    }

    /// <inheritdoc />
    public Task RemoveAsync(string key, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        return RunWithFallbackAsync(
            async () =>
            {
                await _operations.ExecuteAsync(() => _operations.Executor.DeleteAsync(KeyFor(key)), cancellationToken).ConfigureAwait(false);
                await MirrorAsync(() => _fallback!.RemoveAsync(key, cancellationToken)).ConfigureAwait(false);
                return true;
            },
            async fallback =>
            {
                await fallback.RemoveAsync(key, cancellationToken).ConfigureAwait(false);
                return true;
            },
            cancellationToken);
    }

    /// <inheritdoc />
    public Task RemoveByTagAsync(string tag, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tag);
        var normalized = tag.Trim();
        return RunWithFallbackAsync(
            async () =>
            {
                await _operations.ExecuteAsync(
                    () => _operations.Executor.DeleteByTagAsync(TagKeyFor(normalized)),
                    cancellationToken).ConfigureAwait(false);
                await MirrorAsync(() => _fallback!.RemoveByTagAsync(normalized, cancellationToken)).ConfigureAwait(false);
                return true;
            },
            async fallback =>
            {
                await fallback.RemoveByTagAsync(normalized, cancellationToken).ConfigureAwait(false);
                return true;
            },
            cancellationToken);
    }

    private string TagKeyFor(string tag) => _operations.Options.TagPrefix + "out:" + tag.Trim().ToLowerInvariant();

    private async Task<T> RunWithFallbackAsync<T>(
        Func<Task<T>> redisOperation,
        Func<IOutputCacheStore, Task<T>> fallbackOperation,
        CancellationToken cancellationToken)
    {
        try
        {
            return await redisOperation().ConfigureAwait(false);
        }
        catch (ElsieCacheUnavailableException ex) when (_fallback is not null)
        {
            _operations.Logger?.LogWarning(ex, "Redis output cache unavailable; using the configured fallback store.");
            return await fallbackOperation(_fallback).ConfigureAwait(false);
        }
        catch (ElsieCacheUnavailableException)
        {
            throw;
        }
    }

    private async Task MirrorAsync(Func<Task> action)
    {
        if (_fallback is null)
        {
            return;
        }

        try
        {
            await action().ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _operations.Logger?.LogWarning(ex, "Fallback output cache mirror operation failed.");
        }
    }

    private static byte[] SerializeEntry(ElsieOutputCacheEntry entry)
    {
        var stored = new StoredEntry
        {
            StatusCode = entry.StatusCode,
            ContentType = entry.ContentType,
            Body = entry.Body,
            Headers = entry.Headers.ToDictionary(
                static pair => pair.Key,
                static pair => pair.Value.ToList(),
                StringComparer.OrdinalIgnoreCase),
            Tags = entry.Tags.ToList(),
            StoredAt = entry.StoredAt
        };
        return JsonSerializer.SerializeToUtf8Bytes(stored, ElsieJson.DefaultOptions);
    }

    private static ElsieOutputCacheEntry? DeserializeEntry(byte[] bytes)
    {
        try
        {
            var stored = JsonSerializer.Deserialize<StoredEntry>(bytes, ElsieJson.DefaultOptions);
            if (stored is null)
            {
                return null;
            }

            return new ElsieOutputCacheEntry
            {
                StatusCode = stored.StatusCode,
                ContentType = stored.ContentType,
                Body = stored.Body,
                Headers = stored.Headers.ToDictionary(
                    static pair => pair.Key,
                    static pair => (IReadOnlyList<string>)pair.Value,
                    StringComparer.OrdinalIgnoreCase),
                Tags = stored.Tags,
                StoredAt = stored.StoredAt
            };
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private void ValidateOptions()
    {
        if (_operations.Options.DefaultOutputCacheTtl <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(RedisElsieOptions), "DefaultOutputCacheTtl must be positive.");
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        DisposeOwned();
        _ownedConnection?.Dispose();
        GC.SuppressFinalize(this);
    }

    /// <summary>Releases resources held by the instance.</summary>
    public async ValueTask DisposeAsync()
    {
        DisposeOwned();
        if (_ownedConnection is IAsyncDisposable asyncDisposable)
        {
            await asyncDisposable.DisposeAsync().ConfigureAwait(false);
        }
        else
        {
            _ownedConnection?.Dispose();
        }

        GC.SuppressFinalize(this);
    }

    private void DisposeOwned()
    {
        if (_ownsFallback && _fallback is IDisposable disposable)
        {
            disposable.Dispose();
        }
    }

    private sealed class StoredEntry
    {
        public int StatusCode { get; set; }
        public string? ContentType { get; set; }
        public byte[] Body { get; set; } = [];
        public Dictionary<string, List<string>> Headers { get; set; } = new(StringComparer.OrdinalIgnoreCase);
        public List<string> Tags { get; set; } = [];
        public DateTimeOffset StoredAt { get; set; }
    }
}
