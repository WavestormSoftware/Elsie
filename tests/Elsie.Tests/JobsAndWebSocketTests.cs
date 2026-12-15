using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using Elsie.Jobs;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Elsie.Tests;

public class JobsAndWebSocketTests
{
    [Fact]
    public void Cron_parses_steps_ranges_and_lists()
    {
        var every15 = ElsieCron.Parse("*/15 * * * *");
        var next = every15.NextOccurrence(new DateTimeOffset(2026, 1, 1, 10, 7, 0, TimeSpan.Zero));
        Assert.Equal(new DateTimeOffset(2026, 1, 1, 10, 15, 0, TimeSpan.Zero), next);

        var workday = ElsieCron.Parse("0 9 * * 1-5");
        var monday = workday.NextOccurrence(new DateTimeOffset(2026, 1, 3, 12, 0, 0, TimeSpan.Zero)); // Saturday
        Assert.Equal(DayOfWeek.Monday, monday!.Value.DayOfWeek);
        Assert.Equal(9, monday.Value.Hour);

        Assert.Throws<FormatException>(() => ElsieCron.Parse("bad"));
        Assert.Throws<FormatException>(() => ElsieCron.Parse("61 * * * *"));
    }

    private static (ElsieBackgroundQueue Queue, CancellationTokenSource Cts, Task Runner) StartQueue()
    {
        var services = new ServiceCollection().BuildServiceProvider();
        var queue = new ElsieBackgroundQueue(services, new ElsieBackgroundQueueOptions { WorkerCount = 1 });
        var cts = new CancellationTokenSource();
        var runner = queue.RunAsync(cts.Token);
        return (queue, cts, runner);
    }

    [Fact]
    public async Task Delayed_job_runs_after_the_delay()
    {
        var (queue, cts, runner) = StartQueue();
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var queued = await queue.EnqueueAsync(
            (_, _) =>
            {
                done.TrySetResult();
                return Task.CompletedTask;
            },
            new ElsieJobOptions { Delay = TimeSpan.FromMilliseconds(500) });

        Assert.True(queued);
        await Task.Delay(50);
        Assert.False(done.Task.IsCompleted);
        await done.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(1, queue.Processed);

        cts.Cancel();
        await runner;
    }

    [Fact]
    public async Task Retry_job_retries_until_success()
    {
        var (queue, cts, runner) = StartQueue();
        var attempts = 0;
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        await queue.EnqueueAsync(
            (_, _) =>
            {
                if (Interlocked.Increment(ref attempts) < 3)
                {
                    throw new InvalidOperationException("transient");
                }

                done.TrySetResult();
                return Task.CompletedTask;
            },
            new ElsieJobOptions { MaxAttempts = 3, RetryDelay = TimeSpan.FromMilliseconds(10) });

        await done.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(3, attempts);
        Assert.Equal(1, queue.Processed);
        Assert.Equal(0, queue.Failed);

        cts.Cancel();
        await runner;
    }

    [Fact]
    public async Task Recurring_job_runs_repeatedly()
    {
        var (queue, cts, runner) = StartQueue();
        var runs = 0;
        var three = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        queue.ScheduleRecurring("tick", TimeSpan.FromMilliseconds(30), (_, _) =>
        {
            if (Interlocked.Increment(ref runs) >= 3)
            {
                three.TrySetResult();
            }

            return Task.CompletedTask;
        });

        Assert.Contains("tick", queue.RecurringJobs);
        await three.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(runs >= 3);

        cts.Cancel();
        await runner;
    }

    [Fact]
    public void WebSocket_origin_policy_matches_exact_origins()
    {
        var options = new ElsieWebSocketOptions();
        Assert.True(options.IsOriginAllowed("https://anything.example"));

        options.AllowedOrigins.Add("https://app.example");
        Assert.True(options.IsOriginAllowed("https://app.example"));
        Assert.True(options.IsOriginAllowed("HTTPS://APP.EXAMPLE"));
        Assert.False(options.IsOriginAllowed("https://evil.example"));
        Assert.True(options.IsOriginAllowed(null));

        options.AllowedOrigins.Add("*");
        Assert.True(options.IsOriginAllowed("https://evil.example"));
    }

    private sealed class DuplexStream(byte[] input) : Stream
    {
        private readonly MemoryStream _input = new(input);
        private readonly MemoryStream _output = new();

        public byte[] Written => _output.ToArray();

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count) => _input.Read(buffer, offset, count);
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            _input.ReadAsync(buffer, cancellationToken);
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => _output.Write(buffer, offset, count);
        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default) =>
            _output.WriteAsync(buffer, cancellationToken);
    }

    private static byte[] TextFrame(string text)
    {
        var payload = Encoding.UTF8.GetBytes(text);
        var frame = new byte[2 + payload.Length];
        frame[0] = 0x81; // FIN + text
        frame[1] = (byte)payload.Length;
        payload.CopyTo(frame, 2);
        return frame;
    }

    [Fact]
    public async Task WebSocket_json_helpers_round_trip()
    {
        var stream = new DuplexStream(TextFrame("{\"name\":\"ada\",\"count\":2}"));
        await using var ws = new ElsieWebSocket(stream, options: new ElsieWebSocketOptions { RequireMaskedFrames = false });

        var message = await ws.ReceiveJsonAsync<JsonElement>();
        Assert.Equal("ada", message.GetProperty("name").GetString());
        Assert.Equal(2, message.GetProperty("count").GetInt32());

        await ws.SendJsonAsync(new { ok = true });
        var written = stream.Written;
        Assert.True(written.Length > 2);
        Assert.Equal(0x81, written[0]);
        var payload = Encoding.UTF8.GetString(written, 2, written.Length - 2);
        Assert.Contains("\"ok\":true", payload, StringComparison.Ordinal);
    }
}
