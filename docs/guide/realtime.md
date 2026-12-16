# Realtime

## What you will learn

- Accept a WebSocket upgrade inside a route handler.
- Broadcast messages to a room with `ElsieWebSocketHub`.
- Stream Server-Sent Events (SSE) with resume support.
- Know the protocol limits and cancellation behavior.

## Packages

WebSockets and SSE are built into `Elsie.Core` and the `Elsie` host package.

```bash
dotnet add package Elsie
```

## A complete chat and events app

```csharp
using System.Globalization;
using System.Text.Json;
using Elsie;
using Elsie.Realtime;
using Elsie.Web;
using Microsoft.Extensions.DependencyInjection;

ElsieApp.Create(args)
    .Configure(o => o.ScanEntryAssembly = false)
    .Services(s => s.AddSingleton<ElsieWebSocketHub>())
    .Module<RealtimeModule>()
    .Run();

public sealed class RealtimeModule : ElsieModule
{
    public RealtimeModule()
    {
        Get("/chat/{room}", (string room, [FromServices] ElsieWebSocketHub hub) =>
            ElsieResult.WebSocket(async (socket, ct) =>
            {
                using var membership = hub.Join(room, socket);
                string? text;
                while ((text = await socket.ReceiveTextAsync(ct)) is not null)
                {
                    await hub.BroadcastAsync(room, $"{room}: {text}", ct);
                }
            }, "chat.v1"));

        Get("/events", (ElsieRequest request) =>
            ElsieResult.ServerSentEvents(async (sse, ct) =>
            {
                var lastId = ElsieSse.GetLastEventId(request);
                await sse.WriteRetryAsync(3000, ct);

                var sequence = long.TryParse(lastId, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)
                    ? parsed
                    : 0;

                using var ticker = new PeriodicTimer(TimeSpan.FromSeconds(1));
                while (await ticker.WaitForNextTickAsync(ct))
                {
                    sequence++;
                    var payload = JsonSerializer.Serialize(new { tick = sequence });
                    await sse.WriteEventAsync(
                        new ElsieSseEvent(
                            payload,
                            EventName: "tick",
                            Id: sequence.ToString(CultureInfo.InvariantCulture)),
                        ct);
                }
            }));
    }
}
```

Connect a browser WebSocket to talk to another client in the same room:

```javascript
const ws = new WebSocket('ws://127.0.0.1:5000/chat/lobby', ['chat.v1']);
ws.onmessage = (event) => console.log(event.data);
ws.onopen = () => ws.send('hello');
```

Observe SSE with `curl`:

```bash
curl -N -H 'Accept: text/event-stream' http://127.0.0.1:5000/events
```

`ElsieResult.WebSocket(handler, subprotocols...)` writes **101 Switching Protocols** and runs the
handler on the duplex connection. The handler ends when the client disconnects or the server stops;
the `CancellationToken` passed to the handler follows that shutdown.

## WebSocket behavior

- `ElsieWebSocketHub` keeps named `ElsieWebSocketGroup`s. `Join(room, socket)` returns a lease you
  dispose to leave the room. `BroadcastAsync(room, text, ct)` fans out to the room and returns the
  number of sockets reached; `BroadcastAllAsync(text, ct)` sends to every room. Closed sockets are
  dropped automatically.
- Sends are serialized per socket, so broadcasting from several tasks is safe. Writes from the
  handler itself and from a broadcast also go through the same per-socket serializer.
- Subprotocols: pass one or more names to `ElsieResult.WebSocket`; Elsie negotiates the first match
  offered by the client, echoes `Sec-WebSocket-Protocol`, and exposes it as `socket.Subprotocol`.
- Helpers include `SendTextAsync`, `SendBinaryAsync`, `SendJsonAsync`, `ReceiveTextAsync`,
  `ReceiveBinaryAsync`, `ReceiveJsonAsync`, `PingAsync`, and `CloseAsync(status, reason)`.
  `socket.CloseStatus` and `socket.CloseStatusDescription` expose the peer close frame.
- The implementation is RFC 6455: fragments are assembled, pings are answered automatically,
  unmasked client frames fail with **1002**, invalid UTF-8 with **1007**, and oversized messages
  with **1009**. Limits are on `ElsieServerOptions.WebSocket`
  (`ElsieWebSocketOptions.MaxMessageBytes` and `MaxFrameBytes`, 16 MiB by default).
- Set `o.WebSocket.AllowedOrigins.Add("https://app.example")` in `.Server(...)` to reject browser
  upgrades from other origins with **403** before the handshake. `*` allows any origin; requests
  without an `Origin` header (non-browser clients) are allowed.

## Server-Sent Events

`ElsieResult.ServerSentEvents(handler)` sets `Content-Type: text/event-stream`,
`Cache-Control: no-cache`, and `X-Accel-Buffering: no`. Each write flushes. HTTP/1.1 uses chunked
transfer encoding and closes after the stream; HTTP/2 and HTTP/3 stream DATA frames. SSE is never
compressed.

- `sse.WriteEventAsync(new ElsieSseEvent(data, EventName, Id, RetryMs), ct)` or the positional
  overload writes `id:`, `event:`, `retry:`, and `data:` lines in spec order. Multi-line data is
  split into one `data:` line per line.
- `WriteRetryAsync(ms, ct)` emits the reconnect delay; `WriteCommentAsync` and
  `WriteHeartbeatAsync` emit keep-alive comments.
- `ElsieSse.GetLastEventId(request)` reads `Last-Event-ID` or `lastEventId` from the query string
  so you can resume after a reconnect. `ElsieSse.AcceptsEventStream(request)` checks `Accept`.
- Newlines in `id`, `event`, and comment values are rejected. Negative retry values throw
  `ArgumentOutOfRangeException`.
- The handler's cancellation token fires on client disconnect, stream reset, or server shutdown,
  including for HTTP/2 and HTTP/3 streams. Long-running loops should pass it to every wait.
- Both WebSockets and SSE work under the in-memory test host and over HTTP/1.1, HTTP/2, and HTTP/3.

For reverse proxies, disable response buffering (for nginx, `proxy_buffering off;`) and forward
upgrade headers for WebSockets. The deployment page includes a proxy example.

## Next

Continue to [Testing](testing.md). Reference page: [realtime.md](../realtime.md).
