using Elsie.Auth;
using Elsie.Testing;
using Xunit;

namespace Elsie.Auth.Tests;

public class SessionSlidingTests
{
    private sealed class RecordingSessionStore : IElsieSessionStore
    {
        private readonly Dictionary<string, byte[]> _entries = new(StringComparer.Ordinal);
        public int SetCalls;
        public int GetCalls;
        public int RemoveCalls;

        public Task SetAsync(string sessionId, byte[] payload, TimeSpan slidingTtl, CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref SetCalls);
            _entries[sessionId] = payload;
            return Task.CompletedTask;
        }

        public Task<byte[]?> GetAsync(string sessionId, CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref GetCalls);
            _entries.TryGetValue(sessionId, out var payload);
            return Task.FromResult(payload);
        }

        public Task RemoveAsync(string sessionId, CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref RemoveCalls);
            _entries.Remove(sessionId);
            return Task.CompletedTask;
        }

        public int Count => _entries.Count;
    }

    private sealed class AuthSessionModule : ElsieModule
    {
        public AuthSessionModule()
        {
            Post("/login", async (ElsieContext ctx) =>
            {
                await ctx.SignInCookieAsync("ada", ["user"]);
                return ElsieResult.Text("ok");
            });
            Get("/me", (ElsieContext ctx) => ctx.GetUser().Identity?.Name ?? "anon");
            Post("/logout", async (ElsieContext ctx) =>
            {
                await ctx.SignOutAsync();
                return ElsieResult.Text("ok");
            });
        }
    }

    private static ElsieTestHost CreateHost(RecordingSessionStore store, bool sliding)
    {
        return ElsieTestHost.Create(s =>
        {
            s.AddElsieAuth(o =>
            {
                o.Cookie = new ElsieCookieAuthOptions
                {
                    CookieName = "elsie-auth",
                    Secure = false,
                    SlidingExpiration = sliding
                };
                o.Cookie.TicketKeyFromString("test-ticket-key!!");
                o.SessionStore = store;
            });
            s.AddElsieModule<AuthSessionModule>();
        });
    }

    [Fact]
    public async Task Authenticated_request_renews_sliding_session_and_logout_removes_it()
    {
        var store = new RecordingSessionStore();
        await using var host = CreateHost(store, sliding: true);

        (await host.Client.PostAsync("/login", null)).EnsureSuccessStatusCode();
        Assert.Equal(1, store.SetCalls);
        Assert.Equal(1, store.Count);

        var first = await host.Client.GetStringAsync("/me");
        Assert.Equal("ada", first);
        Assert.Equal(1, store.GetCalls);
        Assert.Equal(2, store.SetCalls); // renewal on read

        var second = await host.Client.GetStringAsync("/me");
        Assert.Equal("ada", second);
        Assert.Equal(2, store.GetCalls);
        Assert.Equal(3, store.SetCalls);

        (await host.Client.PostAsync("/logout", null)).EnsureSuccessStatusCode();
        Assert.Equal(1, store.RemoveCalls);
        Assert.Equal(0, store.Count);
    }

    [Fact]
    public async Task Disabled_sliding_expiration_does_not_renew_on_read()
    {
        var store = new RecordingSessionStore();
        await using var host = CreateHost(store, sliding: false);

        (await host.Client.PostAsync("/login", null)).EnsureSuccessStatusCode();
        Assert.Equal(1, store.SetCalls);

        Assert.Equal("ada", await host.Client.GetStringAsync("/me"));
        Assert.Equal(1, store.GetCalls);
        Assert.Equal(1, store.SetCalls);
    }
}
