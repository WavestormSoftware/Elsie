using System.Text.Json;
using Elsie.Caching;
using Microsoft.Extensions.Logging;
using StackExchange.Redis;

namespace Elsie.Extensions.Redis;

/// <summary>
/// Redis-backed <see cref="IElsieSessionDataStore"/> so Core app sessions (<c>ctx.Session()</c>)
/// work across several servers. Stores JSON under <c>{KeyPrefix}app-session:{id}</c> with the
/// session idle timeout as Redis TTL.
/// </summary>
public sealed class RedisElsieSessionDataStore : IElsieSessionDataStore
{
    private readonly RedisElsieOperations _operations;

    /// <summary>Create a session data store over an existing multiplexer (caller keeps ownership).</summary>
    public RedisElsieSessionDataStore(
        IConnectionMultiplexer connection,
        RedisElsieOptions? options = null,
        ILogger? logger = null)
        : this(
            new MultiplexerElsieExecutor(connection ?? throw new ArgumentNullException(nameof(connection))),
            options,
            logger)
    {
    }

    /// <summary>Test seam constructor (no live Redis required).</summary>
    internal RedisElsieSessionDataStore(
        IRedisElsieExecutor executor,
        RedisElsieOptions? options = null,
        ILogger? logger = null)
    {
        _operations = new RedisElsieOperations(executor, options, logger, "Redis session operation");
    }

    /// <summary>Redis key for an app session id (includes the configured prefix).</summary>
    public string KeyFor(string id) => _operations.Options.Prefix + "app-session:" + id;

    /// <inheritdoc />
    public Task<ElsieSessionData?> GetAsync(string id, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        var key = KeyFor(id);
        return _operations.ExecuteAsync(
            async () =>
            {
                var bytes = await _operations.Executor.GetAsync(key).ConfigureAwait(false);
                if (bytes is null)
                {
                    return null;
                }

                try
                {
                    return JsonSerializer.Deserialize<ElsieSessionData>(bytes, ElsieJson.DefaultOptions);
                }
                catch (JsonException)
                {
                    return null;
                }
            },
            cancellationToken);
    }

    /// <inheritdoc />
    public Task SetAsync(
        string id,
        ElsieSessionData data,
        TimeSpan idleTimeout,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        ArgumentNullException.ThrowIfNull(data);
        if (idleTimeout <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(idleTimeout), "Session idle timeout must be positive.");
        }

        var key = KeyFor(id);
        var bytes = JsonSerializer.SerializeToUtf8Bytes(data, ElsieJson.DefaultOptions);
        return _operations.ExecuteAsync(
            async () =>
            {
                await _operations.Executor.SetWithTagsAsync(key, bytes, idleTimeout, []).ConfigureAwait(false);
                return true;
            },
            cancellationToken);
    }

    /// <inheritdoc />
    public Task RemoveAsync(string id, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        var key = KeyFor(id);
        return _operations.ExecuteAsync(
            async () =>
            {
                await _operations.Executor.DeleteAsync(key).ConfigureAwait(false);
                return true;
            },
            cancellationToken);
    }
}
