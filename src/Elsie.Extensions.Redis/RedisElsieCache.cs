using System.Text.Json;
using Elsie.Caching;
using Microsoft.Extensions.Logging;
using StackExchange.Redis;

namespace Elsie.Extensions.Redis;

/// <summary>
/// Redis-backed <see cref="IElsieCache"/> with TTL, tag invalidation, prefixing and
/// stampede-safe distributed get-or-create via a Redis lock. Operations are bounded by
/// <see cref="RedisElsieOptions.OperationTimeoutMilliseconds"/>; on failure they either throw
/// <see cref="ElsieCacheUnavailableException"/> or use the configured fallback cache.
/// </summary>
public sealed class RedisElsieCache : IElsieCache, IDisposable, IAsyncDisposable
{
    private readonly RedisElsieOperations _operations;
    private readonly IConnectionMultiplexer? _ownedConnection;
    private readonly IElsieCache? _fallback;
    private readonly bool _ownsFallback;

    /// <summary>Create a cache over an existing multiplexer (caller keeps ownership).</summary>
    public RedisElsieCache(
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

    private RedisElsieCache(
        IConnectionMultiplexer connection,
        RedisElsieOptions? options,
        ILogger? logger,
        bool ownsConnection)
        : this(new MultiplexerElsieExecutor(connection), options, logger)
    {
        _ownedConnection = ownsConnection ? connection : null;
    }

    /// <summary>Test seam constructor (no live Redis required).</summary>
    internal RedisElsieCache(
        IRedisElsieExecutor executor,
        RedisElsieOptions? options = null,
        ILogger? logger = null)
    {
        _operations = new RedisElsieOperations(executor, options, logger);
        ValidateOptions();
        _fallback = _operations.Options.CacheFallback
            ?? (_operations.Options.UseInMemoryFallback
                ? new InMemoryElsieCache(new ElsieCacheOptions { DefaultTtl = _operations.Options.DefaultCacheTtl })
                : null);
        _ownsFallback = _operations.Options.CacheFallback is null && _operations.Options.UseInMemoryFallback;
    }

    /// <summary>Connect a new owned multiplexer from a connection string.</summary>
    public static async Task<RedisElsieCache> ConnectAsync(
        string connectionString,
        RedisElsieOptions? options = null,
        ILogger? logger = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
        var connection = await ConnectionMultiplexer.ConnectAsync(connectionString).ConfigureAwait(false);
        return new RedisElsieCache(connection, options, logger, ownsConnection: true);
    }

    /// <summary>Redis key for a cache key (includes the configured prefix).</summary>
    public string KeyFor(string key) => _operations.Options.CachePrefix + key;

    /// <inheritdoc />
    public Task<T?> GetAsync<T>(string key, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        return RunWithFallbackAsync(
            async () =>
            {
                var (found, value) = await TryReadRedisAsync<T>(key, cancellationToken).ConfigureAwait(false);
                return found ? value : default;
            },
            fallback => fallback.GetAsync<T>(key, cancellationToken),
            cancellationToken);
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
        var effectiveTtl = ResolveTtl(ttl);
        var bytes = JsonSerializer.SerializeToUtf8Bytes(value, ElsieJson.DefaultOptions);
        var tagKeys = BuildTagKeys(tags);
        return RunWithFallbackAsync(
            async () =>
            {
                await _operations.ExecuteAsync(
                    () => _operations.Executor.SetWithTagsAsync(KeyFor(key), bytes, effectiveTtl, tagKeys),
                    cancellationToken).ConfigureAwait(false);
                await MirrorAsync(
                    () => _fallback!.SetAsync(key, value, effectiveTtl, tags, cancellationToken)).ConfigureAwait(false);
                return true;
            },
            async fallback =>
            {
                await fallback.SetAsync(key, value, effectiveTtl, tags, cancellationToken).ConfigureAwait(false);
                return true;
            },
            cancellationToken);
    }

    /// <inheritdoc />
    public Task<T?> GetOrCreateAsync<T>(
        string key,
        Func<CancellationToken, Task<T>> factory,
        TimeSpan? ttl = null,
        IEnumerable<string>? tags = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        ArgumentNullException.ThrowIfNull(factory);
        var effectiveTtl = ResolveTtl(ttl);

        return RunWithFallbackAsync(
            () => GetOrCreateRedisAsync(key, factory, effectiveTtl, tags, cancellationToken),
            fallback => fallback.GetOrCreateAsync(key, factory, effectiveTtl, tags, cancellationToken),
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

    private async Task<T?> GetOrCreateRedisAsync<T>(
        string key,
        Func<CancellationToken, Task<T>> factory,
        TimeSpan effectiveTtl,
        IEnumerable<string>? tags,
        CancellationToken cancellationToken)
    {
        var first = await TryReadRedisAsync<T>(key, cancellationToken).ConfigureAwait(false);
        if (first.Found)
        {
            return first.Value;
        }

        var lockKey = LockKeyFor(key);
        var token = Guid.NewGuid().ToByteArray();
        var waitUntil = DateTimeOffset.UtcNow + _operations.Options.GetOrCreateWaitTimeout;

        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var acquired = await _operations.ExecuteAsync(
                () => _operations.Executor.SetIfNotExistsAsync(lockKey, token, _operations.Options.LockTtl),
                cancellationToken).ConfigureAwait(false);
            if (acquired)
            {
                try
                {
                    var second = await TryReadRedisAsync<T>(key, cancellationToken).ConfigureAwait(false);
                    if (second.Found)
                    {
                        return second.Value;
                    }

                    var value = await factory(cancellationToken).ConfigureAwait(false);
                    await SetAsync(key, value, effectiveTtl, tags, cancellationToken).ConfigureAwait(false);
                    return value;
                }
                finally
                {
                    await ReleaseLockAsync(lockKey, token).ConfigureAwait(false);
                }
            }

            var remaining = waitUntil - DateTimeOffset.UtcNow;
            if (remaining <= TimeSpan.Zero)
            {
                throw new ElsieCacheUnavailableException(
                    $"Timed out after {_operations.Options.GetOrCreateWaitTimeout.TotalMilliseconds:0} ms waiting for the Redis cache lock.");
            }

            var delay = remaining < _operations.Options.LockRetryDelay ? remaining : _operations.Options.LockRetryDelay;
            await Task.Delay(delay, cancellationToken).ConfigureAwait(false);
            var retry = await TryReadRedisAsync<T>(key, cancellationToken).ConfigureAwait(false);
            if (retry.Found)
            {
                return retry.Value;
            }
        }
    }

    private async Task<(bool Found, T? Value)> TryReadRedisAsync<T>(string key, CancellationToken cancellationToken)
    {
        var bytes = await _operations.ExecuteAsync(
            () => _operations.Executor.GetAsync(KeyFor(key)),
            cancellationToken).ConfigureAwait(false);
        if (bytes is null)
        {
            return (false, default);
        }

        try
        {
            return (true, JsonSerializer.Deserialize<T>(bytes, ElsieJson.DefaultOptions));
        }
        catch (JsonException)
        {
            return (false, default);
        }
    }

    private async Task ReleaseLockAsync(string lockKey, byte[] token)
    {
        try
        {
            await _operations.ExecuteAsync(
                () => _operations.Executor.DeleteIfValueMatchesAsync(lockKey, token),
                CancellationToken.None).ConfigureAwait(false);
        }
        catch (ElsieCacheUnavailableException ex)
        {
            _operations.Logger?.LogWarning(ex, "Failed to release the Redis cache get-or-create lock.");
        }
    }

    private async Task<T> RunWithFallbackAsync<T>(
        Func<Task<T>> redisOperation,
        Func<IElsieCache, Task<T>> fallbackOperation,
        CancellationToken cancellationToken)
    {
        try
        {
            return await redisOperation().ConfigureAwait(false);
        }
        catch (ElsieCacheUnavailableException ex) when (_fallback is not null)
        {
            _operations.Logger?.LogWarning(ex, "Redis cache unavailable; using the configured fallback cache.");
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
            _operations.Logger?.LogWarning(ex, "Fallback cache mirror operation failed.");
        }
    }

    private string[] BuildTagKeys(IEnumerable<string>? tags)
    {
        if (tags is null)
        {
            return [];
        }

        return tags
            .Where(static tag => !string.IsNullOrWhiteSpace(tag))
            .Select(static tag => tag.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(TagKeyFor)
            .ToArray();
    }

    private string TagKeyFor(string tag) => _operations.Options.TagPrefix + "cache:" + tag.Trim().ToLowerInvariant();

    private string LockKeyFor(string key) => _operations.Options.LockPrefix + "cache:" + key;

    private TimeSpan ResolveTtl(TimeSpan? ttl)
    {
        var effective = ttl ?? _operations.Options.DefaultCacheTtl;
        if (effective <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(ttl), "Cache TTL must be positive.");
        }

        return effective;
    }

    private void ValidateOptions()
    {
        if (_operations.Options.DefaultCacheTtl <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(RedisElsieOptions), "DefaultCacheTtl must be positive.");
        }

        if (_operations.Options.GetOrCreateWaitTimeout <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(RedisElsieOptions), "GetOrCreateWaitTimeout must be positive.");
        }

        if (_operations.Options.LockTtl <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(RedisElsieOptions), "LockTtl must be positive.");
        }

        if (_operations.Options.LockRetryDelay <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(RedisElsieOptions), "LockRetryDelay must be positive.");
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
}
