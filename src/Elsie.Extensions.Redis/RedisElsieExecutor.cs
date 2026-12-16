using Elsie.Caching;
using Microsoft.Extensions.Logging;
using StackExchange.Redis;

namespace Elsie.Extensions.Redis;

/// <summary>
/// Test seam for the Redis commands used by the cache and output-cache store. Tests can
/// implement this with an in-memory fake instead of a live Redis server.
/// </summary>
internal interface IRedisElsieExecutor
{
    Task<byte[]?> GetAsync(string key);

    Task SetWithTagsAsync(string key, byte[] value, TimeSpan ttl, string[] tagKeys);

    Task<bool> SetIfNotExistsAsync(string key, byte[] value, TimeSpan ttl);

    Task<bool> DeleteAsync(string key);

    Task<bool> DeleteIfValueMatchesAsync(string key, byte[] expected);

    Task<long> DeleteByTagAsync(string tagKey);
}

internal sealed class MultiplexerElsieExecutor : IRedisElsieExecutor
{
    private const string SetWithTagsScript = """
        local ttl = tonumber(ARGV[1])
        redis.call('SET', KEYS[1], ARGV[2], 'PX', ttl)
        for i = 2, #KEYS do
            redis.call('SADD', KEYS[i], KEYS[1])
            local current = redis.call('PTTL', KEYS[i])
            if current < ttl then
                redis.call('PEXPIRE', KEYS[i], ttl)
            end
        end
        return 1
        """;

    private const string DeleteIfValueMatchesScript = """
        if redis.call('GET', KEYS[1]) == ARGV[1] then
            return redis.call('DEL', KEYS[1])
        end
        return 0
        """;

    private const string DeleteByTagScript = """
        local members = redis.call('SMEMBERS', KEYS[1])
        for _, member in ipairs(members) do
            redis.call('DEL', member)
        end
        redis.call('DEL', KEYS[1])
        return #members
        """;

    private readonly IDatabase _database;

    public MultiplexerElsieExecutor(IConnectionMultiplexer connection)
    {
        ArgumentNullException.ThrowIfNull(connection);
        _database = connection.GetDatabase();
    }

    public async Task<byte[]?> GetAsync(string key)
    {
        var value = await _database.StringGetAsync(key).ConfigureAwait(false);
        return value.IsNull ? null : (byte[]?)value!;
    }

    public async Task SetWithTagsAsync(string key, byte[] value, TimeSpan ttl, string[] tagKeys)
    {
        var ttlMs = Math.Max(1, (long)Math.Ceiling(ttl.TotalMilliseconds));
        var keys = new RedisKey[1 + tagKeys.Length];
        keys[0] = key;
        for (var i = 0; i < tagKeys.Length; i++)
        {
            keys[i + 1] = tagKeys[i];
        }

        await _database.ScriptEvaluateAsync(
            SetWithTagsScript,
            keys,
            [ttlMs, (RedisValue)value]).ConfigureAwait(false);
    }

    public Task<bool> SetIfNotExistsAsync(string key, byte[] value, TimeSpan ttl) =>
        _database.StringSetAsync(key, value, ttl, When.NotExists);

    public Task<bool> DeleteAsync(string key) =>
        _database.KeyDeleteAsync(key);

    public async Task<bool> DeleteIfValueMatchesAsync(string key, byte[] expected)
    {
        var result = await _database.ScriptEvaluateAsync(
            DeleteIfValueMatchesScript,
            [(RedisKey)key],
            [(RedisValue)expected]).ConfigureAwait(false);
        return (long)result > 0;
    }

    public async Task<long> DeleteByTagAsync(string tagKey)
    {
        var result = await _database.ScriptEvaluateAsync(
            DeleteByTagScript,
            [(RedisKey)tagKey],
            []).ConfigureAwait(false);
        return (long)result;
    }
}

/// <summary>Shared timeout and outage classification for Redis stores.</summary>
internal sealed class RedisElsieOperations
{
    private readonly IRedisElsieExecutor _executor;
    private readonly RedisElsieOptions _options;
    private readonly string _operationName;

    public RedisElsieOperations(
        IRedisElsieExecutor executor,
        RedisElsieOptions? options,
        ILogger? logger,
        string operationName = "Redis cache operation")
    {
        _executor = executor ?? throw new ArgumentNullException(nameof(executor));
        _options = options ?? new RedisElsieOptions();
        _operationName = operationName;
        Logger = logger;
    }

    public IRedisElsieExecutor Executor => _executor;

    public RedisElsieOptions Options => _options;

    public ILogger? Logger { get; }

    public async Task<T> ExecuteAsync<T>(Func<Task<T>> operation, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        cts.CancelAfter(_options.Timeout);
        try
        {
            return await operation().WaitAsync(cts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException ex) when (!cancellationToken.IsCancellationRequested)
        {
            throw new ElsieCacheUnavailableException(
                $"{_operationName} timed out after {_options.Timeout.TotalMilliseconds:0} ms.",
                ex);
        }
        catch (Exception ex) when (IsOutage(ex))
        {
            throw new ElsieCacheUnavailableException(
                $"{_operationName} failed: {ex.Message}",
                ex);
        }
    }

    public async Task ExecuteAsync(Func<Task> operation, CancellationToken cancellationToken)
    {
        _ = await ExecuteAsync(
            async () =>
            {
                await operation().ConfigureAwait(false);
                return true;
            },
            cancellationToken).ConfigureAwait(false);
    }

    private static bool IsOutage(Exception exception) =>
        exception is RedisConnectionException
            or RedisTimeoutException
            or TimeoutException
            or OperationCanceledException;
}
