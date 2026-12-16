using Elsie.Caching;
using Elsie.Testing;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Elsie.Tests;

public class CacheTests
{
    private sealed class ManualTimeProvider : TimeProvider
    {
        private DateTimeOffset _now;

        public ManualTimeProvider(DateTimeOffset now) => _now = now;

        public override DateTimeOffset GetUtcNow() => _now;

        public void Advance(TimeSpan by) => _now += by;
    }

    private sealed record Payload(string Name, int Count);

    private sealed class CacheUserModule : ElsieModule
    {
        public static int FactoryCalls;

        public CacheUserModule()
        {
            Get("/cached", async (ctx, ct) =>
            {
                var value = await ctx.Cache().GetOrCreateAsync(
                    "handler-key",
                    _ =>
                    {
                        Interlocked.Increment(ref FactoryCalls);
                        return Task.FromResult("handler-value");
                    },
                    TimeSpan.FromMinutes(1),
                    ["handlers"]);
                return ElsieResult.Text(value!);
            });
        }
    }

    private static InMemoryElsieCache CreateCache(
        ManualTimeProvider time,
        Action<ElsieCacheOptions>? configure = null)
    {
        var options = new ElsieCacheOptions();
        configure?.Invoke(options);
        return new InMemoryElsieCache(options, time);
    }

    [Fact]
    public async Task Ttl_expires_entries_at_manual_time()
    {
        var time = new ManualTimeProvider(new DateTimeOffset(2025, 1, 1, 0, 0, 0, TimeSpan.Zero));
        using var cache = CreateCache(time, o => o.DefaultTtl = TimeSpan.FromMinutes(2));

        await cache.SetAsync("default", new Payload("ada", 1));
        await cache.SetAsync("short", "value", TimeSpan.FromSeconds(10));

        Assert.Equal(new Payload("ada", 1), await cache.GetAsync<Payload>("default"));
        Assert.Equal("value", await cache.GetAsync<string>("short"));

        time.Advance(TimeSpan.FromSeconds(11));
        Assert.Null(await cache.GetAsync<string>("short"));
        Assert.NotNull(await cache.GetAsync<Payload>("default"));

        time.Advance(TimeSpan.FromMinutes(2));
        Assert.Null(await cache.GetAsync<Payload>("default"));
        Assert.Equal(0, cache.Count);
    }

    [Fact]
    public async Task Set_rejects_non_positive_ttl()
    {
        var time = new ManualTimeProvider(DateTimeOffset.UtcNow);
        using var cache = CreateCache(time);

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            cache.SetAsync("key", "value", TimeSpan.Zero));
    }

    [Fact]
    public async Task Get_or_create_runs_factory_once_under_concurrency()
    {
        var time = new ManualTimeProvider(DateTimeOffset.UtcNow);
        using var cache = CreateCache(time);
        var factoryCalls = 0;
        var gate = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

        var tasks = Enumerable.Range(0, 24)
            .Select(_ => cache.GetOrCreateAsync(
                "stampede",
                async _ =>
                {
                    Interlocked.Increment(ref factoryCalls);
                    await gate.Task.ConfigureAwait(false);
                    return "created";
                },
                TimeSpan.FromMinutes(1)))
            .ToArray();

        await WaitUntilAsync(() => Volatile.Read(ref factoryCalls) == 1);
        gate.SetResult(true);

        var results = await Task.WhenAll(tasks);

        Assert.Equal(1, Volatile.Read(ref factoryCalls));
        Assert.All(results, result => Assert.Equal("created", result));
        Assert.Equal("created", await cache.GetAsync<string>("stampede"));
    }

    [Fact]
    public async Task Get_or_create_releases_lock_when_factory_throws()
    {
        var time = new ManualTimeProvider(DateTimeOffset.UtcNow);
        using var cache = CreateCache(time);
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
    public async Task Tag_invalidation_removes_only_matching_entries()
    {
        var time = new ManualTimeProvider(DateTimeOffset.UtcNow);
        using var cache = CreateCache(time);

        await cache.SetAsync("a", 1, tags: ["group", "extra"]);
        await cache.SetAsync("b", 2, tags: ["group"]);
        await cache.SetAsync("c", 3, tags: ["solo"]);

        await cache.RemoveByTagAsync("GROUP");

        Assert.Null(await cache.GetAsync<int?>("a"));
        Assert.Null(await cache.GetAsync<int?>("b"));
        Assert.Equal(3, await cache.GetAsync<int?>("c"));
        Assert.Equal(1, cache.Count);

        await cache.RemoveAsync("c");
        Assert.Equal(0, cache.Count);
        Assert.Equal(0, cache.TotalBytes);
    }

    [Fact]
    public async Task Lru_and_byte_limits_evict_entries()
    {
        var time = new ManualTimeProvider(DateTimeOffset.UtcNow);
        using var byCount = CreateCache(time, o => o.MaxEntries = 2);

        await byCount.SetAsync("a", 1);
        await byCount.SetAsync("b", 2);
        Assert.Equal(1, await byCount.GetAsync<int?>("a")); // refresh a
        await byCount.SetAsync("c", 3);

        Assert.Null(await byCount.GetAsync<int?>("b"));
        Assert.Equal(1, await byCount.GetAsync<int?>("a"));
        Assert.Equal(3, await byCount.GetAsync<int?>("c"));

        using var byBytes = CreateCache(time, o => o.MaxBytes = 40);
        await byBytes.SetAsync("small", "abc");
        Assert.True(byBytes.TotalBytes <= 40);
        await byBytes.SetAsync("big", new string('x', 100));
        Assert.Null(await byBytes.GetAsync<string>("big"));
        Assert.Equal("abc", await byBytes.GetAsync<string>("small"));
        Assert.True(byBytes.TotalBytes <= 40);
    }

    [Fact]
    public async Task Cleanup_sweep_removes_expired_entries_and_tags()
    {
        var time = new ManualTimeProvider(DateTimeOffset.UtcNow);
        using var cache = CreateCache(time, o => o.CleanupInterval = TimeSpan.FromHours(1));

        await cache.SetAsync("expired", "value", TimeSpan.FromSeconds(30), tags: ["tag"]);
        await cache.SetAsync("live", "value", TimeSpan.FromHours(2), tags: ["tag"]);

        time.Advance(TimeSpan.FromMinutes(1));
        Assert.Equal(1, cache.SweepExpired());
        Assert.Null(await cache.GetAsync<string>("expired"));
        Assert.Equal("value", await cache.GetAsync<string>("live"));
        Assert.Equal(1, cache.Count);

        await cache.RemoveByTagAsync("tag");
        Assert.Null(await cache.GetAsync<string>("live"));
        Assert.Equal(0, cache.Count);
    }

    [Fact]
    public async Task Background_cleanup_timer_sweeps_expired_entries()
    {
        using var cache = new InMemoryElsieCache(new ElsieCacheOptions
        {
            CleanupInterval = TimeSpan.FromMilliseconds(20),
            DefaultTtl = TimeSpan.FromMilliseconds(25)
        });

        await cache.SetAsync("timer", "value");
        await WaitUntilAsync(() => cache.Count == 0);
        Assert.Equal(0, cache.Count);
        Assert.Null(await cache.GetAsync<string>("timer"));
    }

    [Fact]
    public void AddElsieCache_registers_in_memory_default()
    {
        var services = new ServiceCollection();
        services.AddElsieCache();
        using var provider = services.BuildServiceProvider();

        var cache = provider.GetRequiredService<IElsieCache>();
        Assert.IsType<InMemoryElsieCache>(cache);
        Assert.NotNull(provider.GetRequiredService<ElsieCacheOptions>());
    }

    [Fact]
    public async Task Handler_uses_cache_via_ctx_cache()
    {
        CacheUserModule.FactoryCalls = 0;
        await using var host = ElsieInMemoryHost.Create(s =>
        {
            s.AddElsieCache();
            s.AddElsieModule<CacheUserModule>();
        });

        var first = await host.GetAsync("/cached");
        var second = await host.GetAsync("/cached");

        Assert.Equal("handler-value", first.ReadAsString());
        Assert.Equal("handler-value", second.ReadAsString());
        Assert.Equal(1, CacheUserModule.FactoryCalls);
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
