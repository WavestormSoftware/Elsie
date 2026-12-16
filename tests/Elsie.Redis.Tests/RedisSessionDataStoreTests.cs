using System.Diagnostics;
using Elsie.Caching;
using Elsie.Extensions.Redis;
using Elsie.Testing;
using Microsoft.Extensions.DependencyInjection;
using StackExchange.Redis;
using Xunit;

namespace Elsie.Redis.Tests;

public class RedisSessionDataStoreTests
{
    private sealed class SessionModule : ElsieModule
    {
        public SessionModule()
        {
            Get("/set", ctx =>
            {
                var session = ctx.Session();
                session.Set("user", "ada");
                session.SetFlash("notice", "saved");
                return ElsieResult.Text("ok");
            });
            Get("/get", ctx =>
            {
                var session = ctx.Session();
                return ElsieResult.Text(
                    $"{session.Get<string>("user") ?? "none"}|{session.GetFlash<string>("notice") ?? "none"}");
            });
            Get("/abandon", ctx =>
            {
                ctx.Session().Abandon();
                return ElsieResult.Text("bye");
            });
        }
    }

    private static ElsieInMemoryHost CreateHost(RedisElsieSessionDataStore store) =>
        ElsieInMemoryHost.Create(s =>
        {
            s.AddElsieSession(o =>
            {
                o.CookieName = "sid";
                o.Secure = false;
            });
            s.AddSingleton<IElsieSessionDataStore>(store);
            s.AddElsieModule<SessionModule>();
        });

    private static string CookieValue(ElsieInMemoryResponse response, string name)
    {
        var setCookie = Assert.Single(response.Headers.GetValues("Set-Cookie"));
        var prefix = name + "=";
        Assert.StartsWith(prefix, setCookie, StringComparison.Ordinal);
        var end = setCookie.IndexOf(';', StringComparison.Ordinal);
        return end < 0 ? setCookie[prefix.Length..] : setCookie[prefix.Length..end];
    }

    private static Dictionary<string, string> CookieHeader(string value) =>
        new(StringComparer.OrdinalIgnoreCase) { ["Cookie"] = $"sid={value}" };

    [Fact]
    public async Task Roundtrip_uses_app_session_prefix_ttl_and_remove()
    {
        var time = new ManualTimeProvider(new DateTimeOffset(2025, 1, 1, 0, 0, 0, TimeSpan.Zero));
        var executor = new FakeRedisElsieExecutor(time);
        var store = new RedisElsieSessionDataStore(executor, new RedisElsieOptions { KeyPrefix = "app" });
        var data = new ElsieSessionData
        {
            Values = { ["user"] = "ada" },
            Flash = { ["notice"] = "saved" }
        };

        await store.SetAsync("sid-1", data, TimeSpan.FromMinutes(10));
        Assert.Equal("app:app-session:sid-1", store.KeyFor("sid-1"));
        Assert.Equal(TimeSpan.FromMinutes(10), executor.Ttls["app:app-session:sid-1"]);

        var loaded = await store.GetAsync("sid-1");
        Assert.NotNull(loaded);
        Assert.Equal("ada", loaded!.Values["user"]);
        Assert.Equal("saved", loaded.Flash["notice"]);

        time.Advance(TimeSpan.FromMinutes(11));
        Assert.Null(await store.GetAsync("sid-1"));

        await store.SetAsync("sid-1", data, TimeSpan.FromMinutes(10));
        await store.RemoveAsync("sid-1");
        Assert.Null(await store.GetAsync("sid-1"));
        Assert.DoesNotContain("app:app-session:sid-1", executor.EntryKeys);
    }

    [Fact]
    public async Task Hanging_or_failing_redis_throws_clear_bounded_error()
    {
        var hangingExecutor = new FakeRedisElsieExecutor { Hanging = true };
        var hangingStore = new RedisElsieSessionDataStore(hangingExecutor, new RedisElsieOptions
        {
            OperationTimeoutMilliseconds = 40
        });
        var watch = Stopwatch.StartNew();
        var timeout = await Assert.ThrowsAsync<ElsieCacheUnavailableException>(() =>
            hangingStore.GetAsync("sid"));
        watch.Stop();
        Assert.Contains("Redis session operation timed out after 40 ms", timeout.Message, StringComparison.Ordinal);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(2), $"Expected bounded timeout, got {watch.Elapsed}.");

        var failingExecutor = new FakeRedisElsieExecutor
        {
            Error = new RedisConnectionException(
                ConnectionFailureType.UnableToConnect,
                CommandFlags.None,
                "simulated outage",
                innerException: null,
                commandStatus: CommandStatus.Unknown)
        };
        var failingStore = new RedisElsieSessionDataStore(failingExecutor);
        var failed = await Assert.ThrowsAsync<ElsieCacheUnavailableException>(() =>
            failingStore.SetAsync("sid", new ElsieSessionData { Values = { ["a"] = "b" } }, TimeSpan.FromMinutes(5)));
        Assert.Contains("Redis session operation failed", failed.Message, StringComparison.Ordinal);
        Assert.Contains("simulated outage", failed.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Ctx_session_is_shared_across_hosts_and_abandon_removes_entry()
    {
        var time = new ManualTimeProvider(DateTimeOffset.UtcNow);
        var executor = new FakeRedisElsieExecutor(time);
        var options = new RedisElsieOptions();
        var firstStore = new RedisElsieSessionDataStore(executor, options);
        var secondStore = new RedisElsieSessionDataStore(executor, options);
        await using var firstHost = CreateHost(firstStore);
        await using var secondHost = CreateHost(secondStore);

        var set = await firstHost.GetAsync("/set");
        var id = CookieValue(set, "sid");
        Assert.Contains($"elsie:app-session:{id}", executor.EntryKeys);

        var fromSecondServer = await secondHost.SendAsync("GET", "/get", headers: CookieHeader(id));
        Assert.Equal("ada|saved", fromSecondServer.ReadAsString());

        var fromFirstServer = await firstHost.SendAsync("GET", "/get", headers: CookieHeader(id));
        Assert.Equal("ada|none", fromFirstServer.ReadAsString());

        var abandon = await secondHost.SendAsync("GET", "/abandon", headers: CookieHeader(id));
        Assert.Contains("Max-Age=0", Assert.Single(abandon.Headers.GetValues("Set-Cookie")), StringComparison.Ordinal);
        Assert.DoesNotContain($"elsie:app-session:{id}", executor.EntryKeys);

        var afterAbandon = await firstHost.SendAsync("GET", "/get", headers: CookieHeader(id));
        Assert.Equal("none|none", afterAbandon.ReadAsString());
    }
}
