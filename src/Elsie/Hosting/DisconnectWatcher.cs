using System.Net.Sockets;

namespace Elsie.Web.Hosting;

/// <summary>
/// Polls a socket while a handler runs; cancels when the client disconnects.
/// Does not consume pipelined bytes. A graceful FIN (half-close) does NOT cancel (the peer
/// may still be reading the response), but a subsequent RST / socket error still fires.
/// Polling is driven by the shared <see cref="ConnectionWatchdog"/> so the per-request path
/// never arms a timer or allocates a task.
/// </summary>
internal sealed class DisconnectWatcher : IDisposable
{
    private readonly Socket _socket;
    private readonly CancellationTokenSource _cts = new();
    private readonly CancellationTokenRegistration _serverRegistration;
    private readonly byte[] _peekBuf = new byte[1];
    private int _emptyReads;
    private int _disposed;
    private int _watching;

    public DisconnectWatcher(Socket socket, CancellationToken serverToken)
    {
        _socket = socket ?? throw new ArgumentNullException(nameof(socket));
        _serverRegistration = serverToken.CanBeCanceled
            ? serverToken.Register(static state => ((DisconnectWatcher)state!).Cancel(), this)
            : default;
    }

    public CancellationToken Token => _cts.Token;

    /// <summary>Start watching the socket for the current request.</summary>
    public void BeginRequest()
    {
        if (Volatile.Read(ref _disposed) != 0 || _cts.IsCancellationRequested)
        {
            return;
        }

        Volatile.Write(ref _emptyReads, 0);
        Volatile.Write(ref _watching, 1);
    }

    /// <summary>Pause watching after the response has been written.</summary>
    public void EndRequest()
    {
        Volatile.Write(ref _watching, 0);
        Volatile.Write(ref _emptyReads, 0);
    }

    internal void PollIfWatching()
    {
        if (Volatile.Read(ref _watching) == 0 || Volatile.Read(ref _disposed) != 0 || _cts.IsCancellationRequested)
        {
            return;
        }

        Poll();
    }

    private void Poll()
    {
        if (Volatile.Read(ref _disposed) != 0 || _cts.IsCancellationRequested)
        {
            return;
        }

        try
        {
            // A socket error (RST / reset) signals a real disconnect — even after a
            // graceful FIN (half-close). (Probe: FIN leaves SelectError false; RST sets
            // it true.) Cancel so RequestAborted fires and the handler unwinds.
            if (_socket.Poll(0, SelectMode.SelectError))
            {
                Cancel();
                return;
            }

            // Readable with no bytes buffered MIGHT be a completed receive (FIN/RST)
            // or a race: the handler drained bytes between our Poll and Available
            // check. Discriminate by requiring two consecutive readable+empty samples
            // 25 ms apart — a live connection with in-flight data cannot stay readable
            // with zero available; only a pending EOF/error completion can. Only then
            // peek (error-code overload, returns immediately: the completion is
            // pending; a bare peek could block and wedge the connection).
            if (_socket.Poll(0, SelectMode.SelectRead) && _socket.Available == 0)
            {
                var emptyReads = Interlocked.Increment(ref _emptyReads);
                if (emptyReads >= 2)
                {
                    var n = _socket.Receive(_peekBuf, 0, 1, SocketFlags.Peek, out var errorCode);
                    if (errorCode != SocketError.Success && errorCode != SocketError.WouldBlock)
                    {
                        // RST (also RST-after-FIN, which Windows does not surface via
                        // SelectError) — real disconnect.
                        Cancel();
                        return;
                    }

                    if (n == 1)
                    {
                        // Data raced in after all — not a close.
                        Volatile.Write(ref _emptyReads, 0);
                    }
                    // n == 0: graceful FIN (half-close). The peer can still be
                    // reading, so aborting the in-flight request would be a false
                    // positive that drops the response. Keep watching so a later RST
                    // still cancels RequestAborted instead of silently stopping at FIN.
                }
            }
            else
            {
                Volatile.Write(ref _emptyReads, 0);
            }
        }
        catch (ObjectDisposedException)
        {
            Cancel();
        }
        catch (SocketException)
        {
            Cancel();
        }
    }

    private void Cancel()
    {
        try
        {
            _cts.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // ignore
        }
    }

    public void Stop() => Cancel();

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        Volatile.Write(ref _watching, 0);
        _serverRegistration.Dispose();
        Cancel();
        _cts.Dispose();
    }
}
