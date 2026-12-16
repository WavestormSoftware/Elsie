using Elsie.Extensions.Auth.Redis;
using Xunit;

namespace Elsie.Auth.Redis.Tests;

public class RedisSessionStoreUnitTests
{
    private sealed class ManualTimeProvider : TimeProvider
    {
        private DateTimeOffset _now;

        public ManualTimeProvider(DateTimeOffset now) => _now = now;

        public override DateTimeOffset GetUtcNow() => _now;

        public void Advance(TimeSpan by) => _now += by;
    }

    private sealed class FakeSessionExecutor : IRedisSessionExecutor
    {
        private readonly object _gate = new();
        private readonly Dictionary<string, Entry> _entries = new(StringComparer.Ordinal);
        private readonly TimeProvider _time;

        public FakeSessionExecutor(TimeProvider time) => _time = time;

        public bool Hanging { get; set; }

        public Exception? Error { get; set; }

        public Dictionary<string, TimeSpan> Ttls { get; } = new(StringComparer.Ordinal);

        public Task<bool> SetAsync(string key, byte[] payload, TimeSpan ttl)
        {
            if (TryFailure<bool>(out var failed))
            {
                return failed;
            }

            lock (_gate)
            {
                _entries[key] = new Entry(payload.ToArray(), _time.GetUtcNow() + ttl);
                Ttls[key] = ttl;
            }

            return Task.FromResult(true);
        }

        public Task<byte[]?> GetAsync(string key)
        {
            if (TryFailure<byte[]?>(out var failed))
            {
                return failed;
            }

            lock (_gate)
            {
                if (!_entries.TryGetValue(key, out var entry))
                {
                    return Task.FromResult<byte[]?>(null);
                }

                if (entry.ExpiresAt <= _time.GetUtcNow())
                {
                    _entries.Remove(key);
                    return Task.FromResult<byte[]?>(null);
                }

                return Task.FromResult<byte[]?>(entry.Payload.ToArray());
            }
        }

        public Task<bool> RemoveAsync(string key)
        {
            if (TryFailure<bool>(out var failed))
            {
                return failed;
            }

            lock (_gate)
            {
                return Task.FromResult(_entries.Remove(key));
            }
        }

        private bool TryFailure<T>(out Task<T> failed)
        {
            if (Hanging)
            {
                failed = Task.Delay(Timeout.InfiniteTimeSpan).ContinueWith(
                    _ => default(T)!,
                    TaskScheduler.Default);
                return true;
            }

            if (Error is not null)
            {
                failed = Task.FromException<T>(Error);
                return true;
            }

            failed = null!;
            return false;
        }

        private sealed record Entry(byte[] Payload, DateTimeOffset ExpiresAt);
    }

    private static RedisSessionStore CreateStore(FakeSessionExecutor executor, RedisSessionStoreOptions? options = null) =>
        new(executor, options);

    [Fact]
    public async Task Set_get_remove_roundtrip_uses_prefix_and_ttl()
    {
        var time = new ManualTimeProvider(DateTimeOffset.UtcNow);
        var executor = new FakeSessionExecutor(time);
        using var store = CreateStore(executor);

        await store.SetAsync("s1", [1, 2, 3], TimeSpan.FromMinutes(5));
        Assert.Equal("elsie:session:s1", store.KeyFor("s1"));
        Assert.Equal(TimeSpan.FromMinutes(5), executor.Ttls["elsie:session:s1"]);
        Assert.Equal(new byte[] { 1, 2, 3 }, await store.GetAsync("s1"));

        await store.RemoveAsync("s1");
        Assert.Null(await store.GetAsync("s1"));
    }

    [Fact]
    public async Task Session_expires_and_sliding_renewal_extends_ttl()
    {
        var time = new ManualTimeProvider(new DateTimeOffset(2025, 1, 1, 0, 0, 0, TimeSpan.Zero));
        var executor = new FakeSessionExecutor(time);
        using var store = CreateStore(executor);

        var ttl = TimeSpan.FromMinutes(10);
        await store.SetAsync("s2", [7], ttl);
        time.Advance(TimeSpan.FromMinutes(6));
        Assert.NotNull(await store.GetAsync("s2"));

        // Renewal is an explicit re-store with a fresh TTL (the auth attacher does this).
        await store.SetAsync("s2", [7], ttl);
        time.Advance(TimeSpan.FromMinutes(6));
        Assert.NotNull(await store.GetAsync("s2"));

        time.Advance(TimeSpan.FromMinutes(5));
        Assert.Null(await store.GetAsync("s2"));
    }

    [Fact]
    public async Task Concurrent_writes_do_not_corrupt_payloads()
    {
        var time = new ManualTimeProvider(DateTimeOffset.UtcNow);
        var executor = new FakeSessionExecutor(time);
        using var store = CreateStore(executor);
        var payloads = Enumerable.Range(0, 40)
            .Select(i => System.Text.Encoding.UTF8.GetBytes($"payload-{i}"))
            .ToArray();

        await Task.WhenAll(payloads.Select((payload, i) =>
            store.SetAsync("shared", payload, TimeSpan.FromMinutes(5))));

        var final = await store.GetAsync("shared");
        Assert.NotNull(final);
        Assert.Contains(payloads, candidate => candidate.AsSpan().SequenceEqual(final));
    }

    [Fact]
    public async Task Custom_prefix_is_applied()
    {
        var time = new ManualTimeProvider(DateTimeOffset.UtcNow);
        var executor = new FakeSessionExecutor(time);
        using var store = CreateStore(executor, new RedisSessionStoreOptions { KeyPrefix = "myapp:session:" });

        await store.SetAsync("s3", [1], TimeSpan.FromMinutes(5));
        Assert.Equal("myapp:session:s3", store.KeyFor("s3"));
        Assert.Contains("myapp:session:s3", executor.Ttls.Keys);
    }

    [Fact]
    public async Task Hanging_operation_times_out_with_clear_error()
    {
        var time = new ManualTimeProvider(DateTimeOffset.UtcNow);
        var executor = new FakeSessionExecutor(time) { Hanging = true };
        using var store = CreateStore(executor, new RedisSessionStoreOptions { OperationTimeoutMilliseconds = 40 });

        var watch = System.Diagnostics.Stopwatch.StartNew();
        var exception = await Assert.ThrowsAsync<TimeoutException>(() => store.GetAsync("hanging"));
        watch.Stop();

        Assert.Contains("40 ms", exception.Message, StringComparison.Ordinal);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(2), $"Expected a bounded timeout, got {watch.Elapsed}.");
    }
}
