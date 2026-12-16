using System.Threading.Channels;
using Microsoft.Extensions.DependencyInjection;

namespace Elsie.Jobs;

/// <summary>Options for <see cref="ElsieBackgroundQueue"/>.</summary>
public sealed class ElsieBackgroundQueueOptions
{
    /// <summary>Maximum queued work items (default 1024). Enqueue fails when full.</summary>
    public int Capacity { get; set; } = 1024;

    /// <summary>Concurrent workers draining the queue (default 1).</summary>
    public int WorkerCount { get; set; } = 1;
}

/// <summary>
/// Fire-and-forget work queue. Each item runs in its own DI scope so scoped services behave like
/// they do in a request.
/// </summary>
public interface IElsieBackgroundQueue
{
    /// <summary>Queue work. Returns false when the queue is full or shutting down.</summary>
    ValueTask<bool> EnqueueAsync(
        Func<IServiceProvider, CancellationToken, Task> work,
        CancellationToken cancellationToken = default);

    /// <summary>Items waiting to be processed.</summary>
    int Count { get; }

    /// <summary>Items completed successfully.</summary>
    long Processed { get; }

    /// <summary>Items that threw.</summary>
    long Failed { get; }
}

/// <summary>Retry/delay options for a queued job.</summary>
public sealed class ElsieJobOptions
{
    /// <summary>Delay before the first attempt (default zero).</summary>
    public TimeSpan Delay { get; set; }

    /// <summary>Total attempts including the first (default 1).</summary>
    public int MaxAttempts { get; set; } = 1;

    /// <summary>Delay between attempts (default 1 second).</summary>
    public TimeSpan RetryDelay { get; set; } = TimeSpan.FromSeconds(1);
}

/// <summary>Delayed, retrying and recurring job scheduling on top of the background queue.</summary>
public interface IElsieJobScheduler
{
    /// <summary>Queue work with a delay and retry policy.</summary>
    ValueTask<bool> EnqueueAsync(
        Func<IServiceProvider, CancellationToken, Task> work,
        ElsieJobOptions options,
        CancellationToken cancellationToken = default);

    /// <summary>Run <paramref name="work"/> every <paramref name="interval"/> until shutdown.</summary>
    void ScheduleRecurring(string name, TimeSpan interval, Func<IServiceProvider, CancellationToken, Task> work);

    /// <summary>Run <paramref name="work"/> on a 5-field cron schedule until shutdown.</summary>
    void ScheduleCron(string name, string cron, Func<IServiceProvider, CancellationToken, Task> work);

    /// <summary>Names of the registered recurring jobs.</summary>
    IReadOnlyCollection<string> RecurringJobs { get; }
}

/// <summary>Bounded channel-backed background queue.</summary>
public sealed class ElsieBackgroundQueue : IElsieBackgroundQueue, IElsieJobScheduler
{
    private readonly Channel<WorkItem> _channel;
    private readonly IServiceProvider _services;
    private readonly ElsieBackgroundQueueOptions _options;
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, byte> _recurring = new(StringComparer.Ordinal);
    private long _processed;
    private long _failed;

    /// <summary>Initializes a new instance of the ElsieBackgroundQueue class.</summary>
    public ElsieBackgroundQueue(IServiceProvider services, ElsieBackgroundQueueOptions? options = null)
    {
        _services = services ?? throw new ArgumentNullException(nameof(services));
        _options = options ?? new ElsieBackgroundQueueOptions();
        _channel = Channel.CreateBounded<WorkItem>(new BoundedChannelOptions(Math.Max(1, _options.Capacity))
        {
            FullMode = BoundedChannelFullMode.Wait,
            SingleReader = _options.WorkerCount == 1,
            SingleWriter = false
        });
    }

    /// <inheritdoc />
    public int Count => _channel.Reader.Count;

    /// <inheritdoc />
    public long Processed => Interlocked.Read(ref _processed);

    /// <inheritdoc />
    public long Failed => Interlocked.Read(ref _failed);

    /// <inheritdoc />
    public ValueTask<bool> EnqueueAsync(
        Func<IServiceProvider, CancellationToken, Task> work,
        CancellationToken cancellationToken = default) =>
        EnqueueAsync(work, new ElsieJobOptions(), cancellationToken);

    /// <inheritdoc />
    public ValueTask<bool> EnqueueAsync(
        Func<IServiceProvider, CancellationToken, Task> work,
        ElsieJobOptions options,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(work);
        ArgumentNullException.ThrowIfNull(options);
        var item = new WorkItem(work, Math.Max(1, options.MaxAttempts), options.RetryDelay);
        if (options.Delay <= TimeSpan.Zero)
        {
            return WriteAsync(item, cancellationToken);
        }

        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(options.Delay, cancellationToken).ConfigureAwait(false);
                await WriteAsync(item, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // Shutdown or caller cancellation: drop the delayed item.
            }
        }, CancellationToken.None);
        return ValueTask.FromResult(true);
    }

    /// <inheritdoc />
    public void ScheduleRecurring(string name, TimeSpan interval, Func<IServiceProvider, CancellationToken, Task> work)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(work);
        if (interval <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(interval), "Interval must be positive.");
        }

        if (!_recurring.TryAdd(name, 0))
        {
            return;
        }

        ScheduleNext(name, interval, work);
    }

    /// <inheritdoc />
    public void ScheduleCron(string name, string cron, Func<IServiceProvider, CancellationToken, Task> work)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(work);
        var schedule = ElsieCron.Parse(cron);
        if (!_recurring.TryAdd(name, 0))
        {
            return;
        }

        ScheduleNextCron(name, schedule, work);
    }

    /// <inheritdoc />
    public IReadOnlyCollection<string> RecurringJobs => _recurring.Keys.ToArray();

    private void ScheduleNext(string name, TimeSpan interval, Func<IServiceProvider, CancellationToken, Task> work)
    {
        _ = EnqueueAsync(async (services, ct) =>
        {
            try
            {
                await work(services, ct).ConfigureAwait(false);
            }
            finally
            {
                if (!ct.IsCancellationRequested)
                {
                    ScheduleNext(name, interval, work);
                }
            }
        }, new ElsieJobOptions { Delay = interval }, CancellationToken.None);
    }

    private void ScheduleNextCron(string name, ElsieCron schedule, Func<IServiceProvider, CancellationToken, Task> work)
    {
        var next = schedule.NextOccurrence(DateTimeOffset.UtcNow);
        if (next is null)
        {
            return;
        }

        var delay = next.Value - DateTimeOffset.UtcNow;
        if (delay < TimeSpan.Zero)
        {
            delay = TimeSpan.Zero;
        }

        _ = EnqueueAsync(async (services, ct) =>
        {
            try
            {
                await work(services, ct).ConfigureAwait(false);
            }
            finally
            {
                if (!ct.IsCancellationRequested)
                {
                    ScheduleNextCron(name, schedule, work);
                }
            }
        }, new ElsieJobOptions { Delay = delay }, CancellationToken.None);
    }

    private ValueTask<bool> WriteAsync(WorkItem item, CancellationToken cancellationToken)
    {
        if (_channel.Writer.TryWrite(item))
        {
            return ValueTask.FromResult(true);
        }

        return WriteSlowAsync(item, cancellationToken);
    }

    /// <summary>Drain the queue until <paramref name="stoppingToken"/> fires or <see cref="Complete"/> is called.</summary>
    public async Task RunAsync(CancellationToken stoppingToken = default)
    {
        try
        {
            await foreach (var item in _channel.Reader.ReadAllAsync(stoppingToken).ConfigureAwait(false))
            {
                await ExecuteAsync(item, stoppingToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Host shutdown.
        }
    }

    /// <summary>Stop accepting work; running readers drain remaining items and finish.</summary>
    public void Complete() => _channel.Writer.TryComplete();

    private async ValueTask<bool> WriteSlowAsync(WorkItem item, CancellationToken cancellationToken)
    {
        try
        {
            await _channel.Writer.WriteAsync(item, cancellationToken).ConfigureAwait(false);
            return true;
        }
        catch (Exception ex) when (ex is ChannelClosedException or OperationCanceledException)
        {
            return false;
        }
    }

    private async Task ExecuteAsync(WorkItem item, CancellationToken cancellationToken)
    {
        for (var attempt = 1; attempt <= item.MaxAttempts; attempt++)
        {
            try
            {
                await using var scope = _services.CreateAsyncScope();
                await item.Work(scope.ServiceProvider, cancellationToken).ConfigureAwait(false);
                Interlocked.Increment(ref _processed);
                return;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                Interlocked.Increment(ref _failed);
                return;
            }
            catch
            {
                if (attempt == item.MaxAttempts)
                {
                    // A failing job must not kill the worker loop; counts are exposed for monitoring.
                    Interlocked.Increment(ref _failed);
                    return;
                }

                try
                {
                    await Task.Delay(item.RetryDelay, cancellationToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    Interlocked.Increment(ref _failed);
                    return;
                }
            }
        }
    }

    private readonly record struct WorkItem(
        Func<IServiceProvider, CancellationToken, Task> Work,
        int MaxAttempts,
        TimeSpan RetryDelay);
}
