using System.Diagnostics;
using Elsie.Caching;
using Elsie.Extensions.Redis;
using StackExchange.Redis;
using Xunit;

namespace Elsie.Redis.Tests;

public class RedisCacheTests
{
    private sealed record Payload(string Name, int Count);

    [Fact]
    public async Task Set_get_remove_roundtrip_uses_prefix_ttl_and_default_ttl()
    {
        var time = new ManualTimeProvider(new DateTimeOffset(2025, 1, 1, 0, 0, 0, TimeSpan.Zero));
        var executor = new FakeRedisElsieExecutor(time);
        var options = new RedisElsieOptions
        {
            KeyPrefix = "app",
            DefaultCacheTtl = TimeSpan.FromMinutes(5)
        };
        using var cache = new RedisElsieCache(executor, options);

        await cache.SetAsync("default", new Payload("ada", 1));
        Assert.Equal("app:cache:default", cache.KeyFor("default"));
        Assert.Equal(TimeSpan.FromMinutes(5), executor.Ttls["app:cache:default"]);
        Assert.Equal(new Payload("ada", 1), await cache.GetAsync<Payload>("default"));

        await cache.SetAsync("short", "value", TimeSpan.FromSeconds(10));
        Assert.Equal(TimeSpan.FromSeconds(10), executor.Ttls["app:cache:short"]);
        Assert.Equal("value", await cache.GetAsync<string>("short"));

        time.Advance(TimeSpan.FromSeconds(11));
        Assert.Null(await cache.GetAsync<string>("short"));
        Assert.NotNull(await cache.GetAsync<Payload>("default"));

        time.Advance(TimeSpan.FromMinutes(5));
        Assert.Null(await cache.GetAsync<Payload>("default"));

        await cache.SetAsync("removed", "value");
        await cache.RemoveAsync("removed");
        Assert.Null(await cache.GetAsync<string>("removed"));
        Assert.DoesNotContain("app:cache:removed", executor.EntryKeys);
    }

    [Fact]
    public async Task Tag_invalidation_removes_only_tagged_entries()
    {
        var time = new ManualTimeProvider(DateTimeOffset.UtcNow);
        var executor = new FakeRedisElsieExecutor(time);
        using var cache = new RedisElsieCache(executor);

        await cache.SetAsync("a", 1, tags: ["group", "other"]);
        await cache.SetAsync("b", 2, tags: ["Group"]);
        await cache.SetAsync("c", 3, tags: ["solo"]);

        Assert.Contains("elsie:tag:cache:group", executor.TagSetKeys);

        await cache.RemoveByTagAsync("group");

        Assert.Null(await cache.GetAsync<int?>("a"));
        Assert.Null(await cache.GetAsync<int?>("b"));
        Assert.Equal(3, await cache.GetAsync<int?>("c"));
    }

    [Fact]
    public async Task Get_or_create_is_single_flight_across_store_instances()
    {
        var time = new ManualTimeProvider(DateTimeOffset.UtcNow);
        var executor = new FakeRedisElsieExecutor(time);
        var options = new RedisElsieOptions
        {
            GetOrCreateWaitTimeout = TimeSpan.FromSeconds(5),
            LockRetryDelay = TimeSpan.FromMilliseconds(5)
        };
        using var firstCache = new RedisElsieCache(executor, options);
        using var secondCache = new RedisElsieCache(executor, options);
        var caches = new[] { firstCache, secondCache };
        var factoryCalls = 0;
        var gate = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

        var tasks = Enumerable.Range(0, 20)
            .Select(i => caches[i % 2].GetOrCreateAsync(
                "shared",
                async _ =>
                {
                    Interlocked.Increment(ref factoryCalls);
                    await gate.Task.ConfigureAwait(false);
                    return "created";
                },
                TimeSpan.FromMinutes(1),
                ["items"]))
            .ToArray();

        await WaitUntilAsync(() => Volatile.Read(ref factoryCalls) == 1);
        gate.SetResult(true);
        var results = await Task.WhenAll(tasks);

        Assert.Equal(1, Volatile.Read(ref factoryCalls));
        Assert.All(results, result => Assert.Equal("created", result));
        Assert.Equal("created", await firstCache.GetAsync<string>("shared"));
        Assert.Equal("created", await secondCache.GetAsync<string>("shared"));
        Assert.Contains("elsie:cache:shared", executor.EntryKeys);
    }

    [Fact]
    public async Task Get_or_create_releases_lock_when_factory_throws()
    {
        var time = new ManualTimeProvider(DateTimeOffset.UtcNow);
        var executor = new FakeRedisElsieExecutor(time);
        using var cache = new RedisElsieCache(executor);
        var calls = 0;

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            cache.GetOrCreateAsync<int>("key", _ =>
            {
                Interlocked.Increment(ref calls);
                throw new InvalidOperationException("source failed");
            }));

        var result = await cache.GetOrCreateAsync("key", _ =>
        {
            Interlocked.Increment(ref calls);
            return Task.FromResult(42);
        });

        Assert.Equal(42, result);
        Assert.Equal(2, Volatile.Read(ref calls));
    }

    [Fact]
    public async Task Get_or_create_waiter_times_out_with_clear_error()
    {
        var time = new ManualTimeProvider(DateTimeOffset.UtcNow);
        var executor = new FakeRedisElsieExecutor(time);
        using var holder = new RedisElsieCache(executor, new RedisElsieOptions
        {
            GetOrCreateWaitTimeout = TimeSpan.FromSeconds(5),
            LockRetryDelay = TimeSpan.FromMilliseconds(5)
        });
        using var waiter = new RedisElsieCache(executor, new RedisElsieOptions
        {
            GetOrCreateWaitTimeout = TimeSpan.FromMilliseconds(60),
            LockRetryDelay = TimeSpan.FromMilliseconds(5)
        });
        var gate = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var holderTask = holder.GetOrCreateAsync("key", async _ =>
        {
            await gate.Task.ConfigureAwait(false);
            return "value";
        });

        await WaitUntilAsync(() => executor.Ttls.Keys.Any(k => k.Contains("lock:", StringComparison.Ordinal)));

        var exception = await Assert.ThrowsAsync<ElsieCacheUnavailableException>(() =>
            waiter.GetOrCreateAsync("key", _ => Task.FromResult("duplicate")));
        Assert.Contains("Timed out", exception.Message, StringComparison.OrdinalIgnoreCase);

        gate.SetResult(true);
        Assert.Equal("value", await holderTask);
    }

    [Fact]
    public async Task Redis_connection_failure_throws_clear_error_without_fallback()
    {
        var executor = new FakeRedisElsieExecutor
        {
            Error = new RedisConnectionException(
                ConnectionFailureType.UnableToConnect,
                CommandFlags.None,
                "simulated outage",
                innerException: null,
                commandStatus: CommandStatus.Unknown)
        };
        using var cache = new RedisElsieCache(executor);

        var get = await Assert.ThrowsAsync<ElsieCacheUnavailableException>(() => cache.GetAsync<string>("k"));
        Assert.Contains("Redis cache operation failed", get.Message, StringComparison.Ordinal);
        Assert.Contains("simulated outage", get.Message, StringComparison.Ordinal);

        var set = await Assert.ThrowsAsync<ElsieCacheUnavailableException>(() =>
            cache.SetAsync("k", "v"));
        Assert.NotNull(set.InnerException);
    }

    [Fact]
    public async Task Hanging_redis_operation_times_out_without_hanging()
    {
        var executor = new FakeRedisElsieExecutor { Hanging = true };
        using var cache = new RedisElsieCache(executor, new RedisElsieOptions
        {
            OperationTimeoutMilliseconds = 40
        });

        var watch = Stopwatch.StartNew();
        var exception = await Assert.ThrowsAsync<ElsieCacheUnavailableException>(() =>
            cache.GetAsync<string>("k"));
        watch.Stop();

        Assert.Contains("timed out after 40 ms", exception.Message, StringComparison.OrdinalIgnoreCase);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(2), $"Expected bounded timeout, got {watch.Elapsed}.");
    }

    [Fact]
    public async Task In_memory_fallback_is_used_when_redis_is_down()
    {
        var executor = new FakeRedisElsieExecutor
        {
            Error = new RedisConnectionException(ConnectionFailureType.UnableToConnect, CommandFlags.None, "simulated outage", innerException: null, commandStatus: CommandStatus.Unknown)
        };
        using var cache = new RedisElsieCache(executor, new RedisElsieOptions
        {
            UseInMemoryFallback = true
        });

        await cache.SetAsync("fallback", "value", TimeSpan.FromMinutes(1), tags: ["tag"]);
        Assert.Equal("value", await cache.GetAsync<string>("fallback"));

        var factoryCalls = 0;
        var gate = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var tasks = Enumerable.Range(0, 12)
            .Select(_ => cache.GetOrCreateAsync("created", async _ =>
            {
                Interlocked.Increment(ref factoryCalls);
                await gate.Task.ConfigureAwait(false);
                return "fresh";
            }))
            .ToArray();
        await WaitUntilAsync(() => Volatile.Read(ref factoryCalls) == 1);
        gate.SetResult(true);
        var results = await Task.WhenAll(tasks);

        Assert.Equal(1, Volatile.Read(ref factoryCalls));
        Assert.All(results, result => Assert.Equal("fresh", result));

        await cache.RemoveByTagAsync("tag");
        Assert.Null(await cache.GetAsync<string>("fallback"));
    }

    [Fact]
    public async Task Caller_cancellation_is_not_treated_as_outage()
    {
        var executor = new FakeRedisElsieExecutor();
        using var cache = new RedisElsieCache(executor, new RedisElsieOptions
        {
            UseInMemoryFallback = true
        });
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            cache.GetAsync<string>("k", cts.Token));
    }

    [Fact]
    public async Task Invalid_options_and_keys_throw()
    {
        var executor = new FakeRedisElsieExecutor();
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new RedisElsieCache(executor, new RedisElsieOptions { DefaultCacheTtl = TimeSpan.Zero }));
        using var cache = new RedisElsieCache(executor);
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            cache.SetAsync("k", "v", TimeSpan.Zero));
        await Assert.ThrowsAsync<ArgumentException>(() => cache.RemoveAsync(" "));
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        var deadline = DateTimeOffset.UtcNow.AddSeconds(2);
        while (!condition())
        {
            if (DateTimeOffset.UtcNow >= deadline)
            {
                throw new TimeoutException("Condition was not met in time.");
            }

            await Task.Delay(10);
        }
    }
}
