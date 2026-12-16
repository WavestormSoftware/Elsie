using System.Collections.Concurrent;
using System.Diagnostics;

namespace Elsie.Web.Hosting;

/// <summary>
/// One process-wide polling loop for connection-level deadlines and disconnect observation.
/// Replaces per-request/per-connection timers and linked cancellation sources on the hot path:
/// each connection registers once and flips flags/deadlines on the request path.
/// </summary>
internal sealed class ConnectionWatchdog : IDisposable
{
    private static readonly ConcurrentDictionary<ConnectionWatchdog, byte> Active = new();
    private static readonly Timer PollTimer = new(static _ => Scan(), null, 25, 25);

    private readonly DisconnectWatcher? _disconnect;
    private readonly CancellationTokenSource _headerCts;
    private long _headerDeadline;
    private int _headerWaiting;
    private int _disposed;

    public ConnectionWatchdog(DisconnectWatcher? disconnect, CancellationToken serverToken)
    {
        _disconnect = disconnect;
        _headerCts = CancellationTokenSource.CreateLinkedTokenSource(serverToken);
        Active.TryAdd(this, 0);
    }

    public CancellationToken HeaderToken => _headerCts.Token;

    public void BeginHeaderWait(TimeSpan timeout)
    {
        if (timeout <= TimeSpan.Zero)
        {
            Volatile.Write(ref _headerWaiting, 0);
            return;
        }

        var now = Stopwatch.GetTimestamp();
        var deadline = now + (long)(timeout.TotalSeconds * Stopwatch.Frequency);
        Volatile.Write(ref _headerDeadline, deadline);
        Volatile.Write(ref _headerWaiting, 1);
    }

    public void EndHeaderWait() => Volatile.Write(ref _headerWaiting, 0);

    public void BeginRequest() => _disconnect?.BeginRequest();

    public void EndRequest() => _disconnect?.EndRequest();

    private static void Scan()
    {
        foreach (var entry in Active)
        {
            entry.Key.Poll();
        }
    }

    private void Poll()
    {
        _disconnect?.PollIfWatching();
        if (Volatile.Read(ref _headerWaiting) == 0)
        {
            return;
        }

        if (Stopwatch.GetTimestamp() < Volatile.Read(ref _headerDeadline))
        {
            return;
        }

        try
        {
            _headerCts.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        Active.TryRemove(this, out _);
        Volatile.Write(ref _headerWaiting, 0);
        _headerCts.Dispose();
    }
}
