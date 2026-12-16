using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text.Json;
using Elsie.Middleware;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Elsie;

/// <summary>Configuration for <see cref="ElsieSessionMiddleware"/>.</summary>
public sealed class ElsieSessionOptions
{
    /// <summary>Session cookie name (default <c>elsie.session</c>).</summary>
    public string CookieName { get; set; } = "elsie.session";

    /// <summary>Server-side idle timeout (default 20 minutes).</summary>
    public TimeSpan IdleTimeout { get; set; } = TimeSpan.FromMinutes(20);

    /// <summary>Cookie path (default <c>/</c>).</summary>
    public string Path { get; set; } = "/";

    /// <summary>
    /// Cookie <c>Secure</c> flag. Defaults to <b>true</b>; set false only for plain-HTTP local
    /// development.
    /// </summary>
    public bool Secure { get; set; } = true;

    /// <summary>Cookie HttpOnly flag (default true).</summary>
    public bool HttpOnly { get; set; } = true;

    /// <summary>Cookie SameSite value (default Lax).</summary>
    public ElsieSameSite SameSite { get; set; } = ElsieSameSite.Lax;

    /// <summary>Refresh the server-side idle timeout on every request (default true).</summary>
    public bool SlidingExpiration { get; set; } = true;

    /// <summary>Maximum entries kept by the default in-memory store (default 100k).</summary>
    public int MaxEntries { get; set; } = 100_000;
}

/// <summary>Serialized session state stored by <see cref="IElsieSessionDataStore"/>.</summary>
public sealed class ElsieSessionData
{
    /// <summary>Session values (JSON strings).</summary>
    public Dictionary<string, string> Values { get; init; } = new(StringComparer.Ordinal);

    /// <summary>Flash values (read once).</summary>
    public Dictionary<string, string> Flash { get; init; } = new(StringComparer.Ordinal);

    /// <summary>Last time the session was loaded or saved (UTC).</summary>
    public DateTimeOffset LastSeen { get; set; } = DateTimeOffset.UtcNow;
}

/// <summary>Storage seam for server-side sessions (default: bounded in-memory store).</summary>
public interface IElsieSessionDataStore
{
    /// <summary>Gets async.</summary>
    Task<ElsieSessionData?> GetAsync(string id, CancellationToken cancellationToken = default);

    /// <summary>Sets async.</summary>
    Task SetAsync(string id, ElsieSessionData data, TimeSpan idleTimeout, CancellationToken cancellationToken = default);

    /// <summary>Removes async.</summary>
    Task RemoveAsync(string id, CancellationToken cancellationToken = default);
}

/// <summary>Thread-safe bounded in-memory session store with idle expiry.</summary>
public sealed class InMemoryElsieSessionDataStore : IElsieSessionDataStore
{
    private readonly ConcurrentDictionary<string, Entry> _entries = new(StringComparer.Ordinal);
    private readonly int _maxEntries;

    /// <summary>Initializes a new instance of the InMemoryElsieSessionDataStore class.</summary>
    public InMemoryElsieSessionDataStore(ElsieSessionOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        _maxEntries = Math.Max(1, options.MaxEntries);
    }

    /// <summary>Current entry count (diagnostics/tests).</summary>
    public int Count => _entries.Count;

    /// <summary>Gets async.</summary>
    public Task<ElsieSessionData?> GetAsync(string id, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!_entries.TryGetValue(id, out var entry))
        {
            return Task.FromResult<ElsieSessionData?>(null);
        }

        if (entry.ExpiresAt <= DateTimeOffset.UtcNow)
        {
            _entries.TryRemove(id, out _);
            return Task.FromResult<ElsieSessionData?>(null);
        }

        entry.Data.LastSeen = DateTimeOffset.UtcNow;
        return Task.FromResult<ElsieSessionData?>(entry.Data);
    }

    /// <summary>Sets async.</summary>
    public Task SetAsync(string id, ElsieSessionData data, TimeSpan idleTimeout, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(data);
        cancellationToken.ThrowIfCancellationRequested();
        data.LastSeen = DateTimeOffset.UtcNow;
        _entries[id] = new Entry(data, DateTimeOffset.UtcNow.Add(idleTimeout));
        if (_entries.Count > _maxEntries)
        {
            // Evict the oldest entries; bounded memory matters more than perfect LRU here.
            foreach (var pair in _entries.OrderBy(static p => p.Value.Data.LastSeen).Take(_entries.Count - _maxEntries))
            {
                _entries.TryRemove(pair.Key, out _);
            }
        }

        return Task.CompletedTask;
    }

    /// <summary>Removes async.</summary>
    public Task RemoveAsync(string id, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _entries.TryRemove(id, out _);
        return Task.CompletedTask;
    }

    private sealed record Entry(ElsieSessionData Data, DateTimeOffset ExpiresAt);
}

/// <summary>
/// Per-request session: typed values, read-once flash values, id regeneration and abandon.
/// Loaded and saved by <see cref="ElsieSessionMiddleware"/>; get it with <c>ctx.Session()</c>.
/// </summary>
public sealed class ElsieSession
{
    private readonly ElsieSessionData _data;

    internal ElsieSession(string id, ElsieSessionData data, bool isNew)
    {
        Id = id;
        _data = data;
        IsNew = isNew;
    }

    /// <summary>Opaque session id (the cookie value).</summary>
    public string Id { get; private set; }

    /// <summary>True when this request created the session.</summary>
    public bool IsNew { get; internal set; }

    /// <summary>True when the session changed and must be saved.</summary>
    public bool IsDirty { get; private set; }

    /// <summary>True when the session was abandoned (cookie deleted, store entry removed).</summary>
    public bool IsAbandoned { get; private set; }

    /// <summary>Keys with a value in this session.</summary>
    public IReadOnlyCollection<string> Keys => _data.Values.Keys;

    /// <summary>Read a typed value, or default when absent.</summary>
    public T? Get<T>(string key)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        return _data.Values.TryGetValue(key, out var json)
            ? JsonSerializer.Deserialize<T>(json, ElsieJson.DefaultOptions)
            : default;
    }

    /// <summary>Read a typed value; false when absent.</summary>
    public bool TryGet<T>(string key, out T? value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        if (_data.Values.TryGetValue(key, out var json))
        {
            value = JsonSerializer.Deserialize<T>(json, ElsieJson.DefaultOptions);
            return true;
        }

        value = default;
        return false;
    }

    /// <summary>Store a typed value (JSON serialized).</summary>
    public void Set<T>(string key, T value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        _data.Values[key] = JsonSerializer.Serialize(value, ElsieJson.DefaultOptions);
        IsDirty = true;
    }

    /// <summary>Remove one value.</summary>
    public bool Remove(string key)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        if (_data.Values.Remove(key))
        {
            IsDirty = true;
            return true;
        }

        return false;
    }

    /// <summary>Remove every value and flash entry.</summary>
    public void Clear()
    {
        _data.Values.Clear();
        _data.Flash.Clear();
        IsDirty = true;
    }

    /// <summary>Rotate the session id (call after sign-in to prevent session fixation).</summary>
    public void RegenerateId()
    {
        Id = NewId();
        IsNew = true;
        IsDirty = true;
    }

    /// <summary>Delete the session: the middleware removes the store entry and expires the cookie.</summary>
    public void Abandon()
    {
        IsAbandoned = true;
        IsDirty = true;
        _data.Values.Clear();
        _data.Flash.Clear();
    }

    /// <summary>Store a flash value (read once on a later request).</summary>
    public void SetFlash<T>(string key, T value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        _data.Flash[key] = JsonSerializer.Serialize(value, ElsieJson.DefaultOptions);
        IsDirty = true;
    }

    /// <summary>Read and remove a flash value (read once).</summary>
    public T? GetFlash<T>(string key)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        if (!_data.Flash.TryGetValue(key, out var json))
        {
            return default;
        }

        _data.Flash.Remove(key);
        IsDirty = true;
        return JsonSerializer.Deserialize<T>(json, ElsieJson.DefaultOptions);
    }

    /// <summary>Read a flash value without consuming it.</summary>
    public T? PeekFlash<T>(string key)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        return _data.Flash.TryGetValue(key, out var json)
            ? JsonSerializer.Deserialize<T>(json, ElsieJson.DefaultOptions)
            : default;
    }

    /// <summary>True when a flash value exists.</summary>
    public bool HasFlash(string key)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        return _data.Flash.ContainsKey(key);
    }

    internal ElsieSessionData Data => _data;

    internal static string NewId() =>
        Convert.ToBase64String(RandomNumberGenerator.GetBytes(32))
            .TrimEnd('=')
            .Replace('+', '-')
            .Replace('/', '_');
}

/// <summary>Loads/saves <see cref="ElsieSession"/> around the request pipeline.</summary>
public sealed class ElsieSessionMiddleware : IElsieMiddleware
{
    internal const string ItemKey = "__elsie_session";

    private readonly ElsieSessionOptions _options;
    private readonly IElsieSessionDataStore _store;

    /// <summary>Initializes a new instance of the ElsieSessionMiddleware class.</summary>
    public ElsieSessionMiddleware(ElsieSessionOptions options, IElsieSessionDataStore store)
    {
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _store = store ?? throw new ArgumentNullException(nameof(store));
    }

    /// <summary>Runs the middleware for the request.</summary>
    public async Task InvokeAsync(ElsieContext context, ElsieMiddlewareDelegate next)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(next);

        var cookieId = context.Request.GetCookie(_options.CookieName);
        ElsieSessionData? data = null;
        if (!string.IsNullOrWhiteSpace(cookieId))
        {
            data = await _store.GetAsync(cookieId, context.DispatchCancellationToken).ConfigureAwait(false);
        }

        var isNew = data is null;
        data ??= new ElsieSessionData();
        var session = new ElsieSession(cookieId ?? ElsieSession.NewId(), data, isNew);
        context.Request.Items[ItemKey] = session;

        await next(context).ConfigureAwait(false);

        if (session.IsAbandoned)
        {
            if (!string.IsNullOrWhiteSpace(cookieId))
            {
                await _store.RemoveAsync(cookieId, context.DispatchCancellationToken).ConfigureAwait(false);
            }

            context.Response.DeleteCookie(_options.CookieName, CookieOptions());
            return;
        }

        if (session.IsNew && !session.IsDirty)
        {
            return;
        }

        if (session.IsNew && !string.IsNullOrWhiteSpace(cookieId) && cookieId != session.Id)
        {
            await _store.RemoveAsync(cookieId, context.DispatchCancellationToken).ConfigureAwait(false);
        }

        if (session.IsDirty || session.IsNew || _options.SlidingExpiration)
        {
            await _store.SetAsync(session.Id, data, _options.IdleTimeout, context.DispatchCancellationToken)
                .ConfigureAwait(false);
        }

        if (session.IsNew || session.IsDirty)
        {
            context.Response.SetCookie(_options.CookieName, session.Id, CookieOptions());
        }
    }

    private ElsieCookieOptions CookieOptions() => new()
    {
        Path = _options.Path,
        HttpOnly = _options.HttpOnly,
        Secure = _options.Secure,
        SameSite = _options.SameSite
    };
}

/// <summary>Session DI registration and context access.</summary>
public static class ElsieSessionExtensions
{
    /// <summary>
    /// Register the server-side session middleware (default in-memory store). The session cookie is
    /// HttpOnly, SameSite=Lax and a browser-session cookie; the idle timeout lives on the server.
    /// </summary>
    public static IServiceCollection AddElsieSession(
        this IServiceCollection services,
        Action<ElsieSessionOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.AddElsie();
        var options = new ElsieSessionOptions();
        configure?.Invoke(options);
        services.AddSingleton(options);
        services.TryAddSingleton<IElsieSessionDataStore, InMemoryElsieSessionDataStore>();
        services.TryAddSingleton<ElsieSessionMiddleware>();
        services.AddSingleton(new ElsieMiddlewareSetup(p => p.Use<ElsieSessionMiddleware>()));
        return services;
    }

    /// <summary>The current request's session (created on first access).</summary>
    public static ElsieSession Session(this ElsieContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (context.Request.Items.TryGetValue(ElsieSessionMiddleware.ItemKey, out var value) &&
            value is ElsieSession session)
        {
            return session;
        }

        throw new InvalidOperationException(
            "No session is available. Register AddElsieSession() and call ctx.Session() inside a request.");
    }
}
