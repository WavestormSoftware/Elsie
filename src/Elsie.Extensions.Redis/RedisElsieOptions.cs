using Elsie.Caching;
using Elsie.Middleware;

namespace Elsie.Extensions.Redis;

/// <summary>Options shared by the Redis app cache and distributed output-cache store.</summary>
public sealed class RedisElsieOptions
{
    /// <summary>
    /// Base key prefix. Default <c>elsie:</c>; the cache uses <c>{prefix}cache:</c>, the output
    /// cache <c>{prefix}out:</c>, tag indexes <c>{prefix}tag:</c>, locks <c>{prefix}lock:</c> and
    /// app sessions (<c>ctx.Session()</c>) <c>{prefix}app-session:</c>.
    /// </summary>
    public string KeyPrefix { get; set; } = "elsie:";

    /// <summary>
    /// Maximum wall time for a single Redis operation before it fails as unavailable. Default 100 ms.
    /// Operations never wait longer than this; use a fallback store for fail-soft behavior.
    /// </summary>
    public int OperationTimeoutMilliseconds { get; set; } = 100;

    /// <summary>TTL used by the app cache when callers omit one. Default 5 minutes.</summary>
    public TimeSpan DefaultCacheTtl { get; set; } = TimeSpan.FromMinutes(5);

    /// <summary>TTL used when the output cache calls the non-TTL <c>SetAsync</c> overload. Default 1 minute.</summary>
    public TimeSpan DefaultOutputCacheTtl { get; set; } = TimeSpan.FromMinutes(1);

    /// <summary>How long a distributed get-or-create waiter waits for the lock holder. Default 10 seconds.</summary>
    public TimeSpan GetOrCreateWaitTimeout { get; set; } = TimeSpan.FromSeconds(10);

    /// <summary>Expiry for the Redis get-or-create lock key. Default 30 seconds.</summary>
    public TimeSpan LockTtl { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>Delay between get-or-create lock/cache polls. Default 25 ms.</summary>
    public TimeSpan LockRetryDelay { get; set; } = TimeSpan.FromMilliseconds(25);

    /// <summary>
    /// Use a bounded in-memory fallback when Redis is unavailable (default false). Without a
    /// fallback, operations throw <see cref="ElsieCacheUnavailableException"/> after the timeout.
    /// </summary>
    public bool UseInMemoryFallback { get; set; }

    /// <summary>Optional explicit fallback cache used while Redis is unavailable.</summary>
    public IElsieCache? CacheFallback { get; set; }

    /// <summary>Optional explicit fallback output-cache store used while Redis is unavailable.</summary>
    public IOutputCacheStore? OutputCacheFallback { get; set; }

    internal string Prefix
    {
        get
        {
            var prefix = string.IsNullOrWhiteSpace(KeyPrefix) ? "elsie:" : KeyPrefix;
            return prefix.EndsWith(':') ? prefix : prefix + ":";
        }
    }

    internal string CachePrefix => Prefix + "cache:";

    internal string OutputCachePrefix => Prefix + "out:";

    internal string TagPrefix => Prefix + "tag:";

    internal string LockPrefix => Prefix + "lock:";

    internal TimeSpan Timeout =>
        OperationTimeoutMilliseconds > 0
            ? TimeSpan.FromMilliseconds(OperationTimeoutMilliseconds)
            : TimeSpan.FromMilliseconds(100);
}
