using System.Diagnostics;
using Elsie.Caching;
using Elsie.Endpoints;
using Elsie.Extensions.Redis;
using Elsie.Middleware;
using Elsie.Testing;
using Microsoft.Extensions.DependencyInjection;
using StackExchange.Redis;
using Xunit;

namespace Elsie.Redis.Tests;

public class RedisOutputCacheTests
{
    private sealed class CacheModule : ElsieModule
    {
        public static int HitCount;

        public CacheModule()
        {
            Get("/value", () =>
            {
                var n = Interlocked.Increment(ref HitCount);
                return ElsieResult.Text($"v{n}").WithETag($"\"v{n}\"");
            });
            Get("/tagged", () =>
            {
                var n = Interlocked.Increment(ref HitCount);
                return ElsieResult.Text($"tagged-{n}");
            }).WithOutputCacheTag("items");
        }
    }

    private static ElsieOutputCacheEntry Entry(string body, params string[] tags) => new()
    {
        StatusCode = 201,
        ContentType = "text/plain; charset=utf-8",
        Body = System.Text.Encoding.UTF8.GetBytes(body),
        Headers = new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase)
        {
            ["X-Test"] = ["one", "two"]
        },
        Tags = tags,
        StoredAt = DateTimeOffset.UtcNow
    };

    [Fact]
    public async Task Roundtrip_preserves_entry_fields_and_applies_ttl()
    {
        var time = new ManualTimeProvider(new DateTimeOffset(2025, 1, 1, 0, 0, 0, TimeSpan.Zero));
        var executor = new FakeRedisElsieExecutor(time);
        using var store = new RedisOutputCacheStore(executor, new RedisElsieOptions
        {
            KeyPrefix = "app:",
            DefaultOutputCacheTtl = TimeSpan.FromMinutes(2)
        });

        await store.SetWithTtlAsync("key", Entry("hello", "items"), TimeSpan.FromSeconds(30));
        Assert.Equal("app:out:key", store.KeyFor("key"));
        Assert.Equal(TimeSpan.FromSeconds(30), executor.Ttls["app:out:key"]);
        Assert.Contains("app:tag:out:items", executor.TagSetKeys);

        var read = await store.GetAsync("key");
        Assert.NotNull(read);
        Assert.Equal(201, read!.StatusCode);
        Assert.Equal("text/plain; charset=utf-8", read.ContentType);
        Assert.Equal("hello", System.Text.Encoding.UTF8.GetString(read.Body));
        Assert.Equal(["one", "two"], read.Headers["X-Test"]);
        Assert.Equal(["items"], read.Tags);

        time.Advance(TimeSpan.FromSeconds(31));
        Assert.Null(await store.GetAsync("key"));

        await store.SetAsync("default", Entry("body"));
        Assert.Equal(TimeSpan.FromMinutes(2), executor.Ttls["app:out:default"]);
    }

    [Fact]
    public async Task Tag_invalidation_and_key_removal_delete_entries()
    {
        var executor = new FakeRedisElsieExecutor();
        using var store = new RedisOutputCacheStore(executor);

        await store.SetAsync("a", Entry("a", "items", "other"));
        await store.SetAsync("b", Entry("b", "items"));
        await store.SetAsync("c", Entry("c", "solo"));

        await store.RemoveByTagAsync("items");
        Assert.Null(await store.GetAsync("a"));
        Assert.Null(await store.GetAsync("b"));
        Assert.NotNull(await store.GetAsync("c"));

        await store.RemoveAsync("c");
        Assert.Null(await store.GetAsync("c"));
    }

    [Fact]
    public async Task Cached_page_is_shared_across_hosts_using_redis_store()
    {
        CacheModule.HitCount = 0;
        var executor = new FakeRedisElsieExecutor();
        var options = new RedisElsieOptions();
        using var firstStore = new RedisOutputCacheStore(executor, options);
        using var secondStore = new RedisOutputCacheStore(executor, options);

        await using var firstHost = ElsieInMemoryHost.Create(s =>
        {
            s.AddSingleton<IOutputCacheStore>(firstStore);
            s.AddOutputCaching();
            s.AddElsieModule<CacheModule>();
        });
        await using var secondHost = ElsieInMemoryHost.Create(s =>
        {
            s.AddSingleton<IOutputCacheStore>(secondStore);
            s.AddOutputCaching();
            s.AddElsieModule<CacheModule>();
        });

        var first = await firstHost.GetAsync("/value");
        Assert.Equal("v1", first.ReadAsString());
        Assert.Equal(1, CacheModule.HitCount);

        var fromSecondServer = await secondHost.GetAsync("/value");
        Assert.Equal("v1", fromSecondServer.ReadAsString());
        Assert.Equal(1, CacheModule.HitCount);
        Assert.Equal("\"v1\"", fromSecondServer.Headers["ETag"]);
    }

    [Fact]
    public async Task Output_cache_tag_invalidation_works_across_hosts()
    {
        CacheModule.HitCount = 0;
        var executor = new FakeRedisElsieExecutor();
        using var firstStore = new RedisOutputCacheStore(executor);
        using var secondStore = new RedisOutputCacheStore(executor);

        await using var firstHost = ElsieInMemoryHost.Create(s =>
        {
            s.AddSingleton<IOutputCacheStore>(firstStore);
            s.AddOutputCaching();
            s.AddElsieModule<CacheModule>();
        });
        await using var secondHost = ElsieInMemoryHost.Create(s =>
        {
            s.AddSingleton<IOutputCacheStore>(secondStore);
            s.AddOutputCaching();
            s.AddElsieModule<CacheModule>();
        });

        Assert.Equal("tagged-1", (await firstHost.GetAsync("/tagged")).ReadAsString());
        Assert.Equal("tagged-1", (await secondHost.GetAsync("/tagged")).ReadAsString());
        Assert.Equal(1, CacheModule.HitCount);

        await firstStore.RemoveByTagAsync("items");

        Assert.Equal("tagged-2", (await secondHost.GetAsync("/tagged")).ReadAsString());
        Assert.Equal(2, CacheModule.HitCount);
    }

    [Fact]
    public async Task Output_cache_outage_is_bounded_and_can_use_fallback()
    {
        var hangingExecutor = new FakeRedisElsieExecutor { Hanging = true };
        using var hangingStore = new RedisOutputCacheStore(hangingExecutor, new RedisElsieOptions
        {
            OperationTimeoutMilliseconds = 40
        });

        var watch = Stopwatch.StartNew();
        var exception = await Assert.ThrowsAsync<ElsieCacheUnavailableException>(() =>
            hangingStore.GetAsync("key"));
        watch.Stop();
        Assert.Contains("timed out after 40 ms", exception.Message, StringComparison.OrdinalIgnoreCase);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(2));

        var failingExecutor = new FakeRedisElsieExecutor
        {
            Error = new RedisConnectionException(ConnectionFailureType.UnableToConnect, CommandFlags.None, "simulated outage", innerException: null, commandStatus: CommandStatus.Unknown)
        };
        using var fallbackStore = new RedisOutputCacheStore(failingExecutor, new RedisElsieOptions
        {
            UseInMemoryFallback = true
        });

        await fallbackStore.SetWithTtlAsync("key", Entry("fallback"), TimeSpan.FromMinutes(1));
        var cached = await fallbackStore.GetAsync("key");
        Assert.NotNull(cached);
        Assert.Equal("fallback", System.Text.Encoding.UTF8.GetString(cached!.Body));
        await fallbackStore.RemoveAsync("key");
        Assert.Null(await fallbackStore.GetAsync("key"));
    }
}
