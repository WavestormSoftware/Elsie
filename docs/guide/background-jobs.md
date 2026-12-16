# Background jobs

## What you will learn

- Enable the bounded background queue and its hosted workers.
- Enqueue fire-and-forget work with its own DI scope.
- Add delays, retries, recurring jobs, and cron schedules.
- Handle a full queue and monitor job counts honestly.

## Packages

Background jobs live in `Elsie.Core` and are wired by the `Elsie` host package.

```bash
dotnet add package Elsie
```

## A complete signup app

```csharp
using Elsie;
using Elsie.Jobs;
using Elsie.Web;
using Microsoft.Extensions.DependencyInjection;

ElsieApp.Create(args)
    .Configure(o => o.ScanEntryAssembly = false)
    .BackgroundJobs(o =>
    {
        o.Capacity = 2048;
        o.WorkerCount = 4;
    })
    .Services(s =>
    {
        s.AddSingleton<IEmailSender, ConsoleEmailSender>();
        // The queue implements IElsieJobScheduler; expose the interface for scheduling.
        s.AddSingleton<IElsieJobScheduler>(sp => sp.GetRequiredService<ElsieBackgroundQueue>());
    })
    .Module<SignupModule>()
    .Run();

public interface IEmailSender
{
    Task SendWelcomeAsync(string email, CancellationToken cancellationToken);
}

public sealed class ConsoleEmailSender : IEmailSender
{
    public Task SendWelcomeAsync(string email, CancellationToken cancellationToken)
    {
        Console.WriteLine($"[email] welcome {email}");
        return Task.CompletedTask;
    }
}

public sealed class SignupModule : ElsieModule
{
    public SignupModule(IElsieJobScheduler scheduler)
    {
        scheduler.ScheduleRecurring("cleanup", TimeSpan.FromHours(1), async (services, ct) =>
        {
            var mailer = services.GetRequiredService<IEmailSender>();
            await mailer.SendWelcomeAsync("hourly cleanup check", ct);
        });

        scheduler.ScheduleCron("nightly", "0 2 * * *", async (services, ct) =>
        {
            var mailer = services.GetRequiredService<IEmailSender>();
            await mailer.SendWelcomeAsync("nightly report", ct);
        });

        Post("/signup", async (string email, ElsieContext ctx, [FromServices] IElsieBackgroundQueue jobs) =>
        {
            if (string.IsNullOrWhiteSpace(email))
            {
                return ElsieResults.Problem(400, "Bad Request", "email is required.");
            }

            var queued = await jobs.EnqueueAsync(async (provider, ct) =>
            {
                var mailer = provider.GetRequiredService<IEmailSender>();
                await mailer.SendWelcomeAsync(email, ct);
            }, ctx.RequestAborted);

            return queued
                ? ElsieResults.Accepted(new { queued = true })
                : ElsieResults.Status(503);
        });

        Post("/signup/retry", async (string email, [FromServices] IElsieJobScheduler jobs, CancellationToken ct) =>
        {
            var queued = await jobs.EnqueueAsync(
                async (provider, token) =>
                {
                    var mailer = provider.GetRequiredService<IEmailSender>();
                    await mailer.SendWelcomeAsync(email, token);
                },
                new ElsieJobOptions
                {
                    Delay = TimeSpan.FromMinutes(5),
                    MaxAttempts = 3,
                    RetryDelay = TimeSpan.FromSeconds(2),
                },
                ct);

            return queued
                ? ElsieResults.Accepted(new { queued = true })
                : ElsieResults.Status(503);
        });
    }
}
```

Try the immediate and delayed paths:

```bash
curl -i -X POST 'http://127.0.0.1:5000/signup?email=ada@example.com'
curl -i -X POST 'http://127.0.0.1:5000/signup/retry?email=ada@example.com'
```

The delayed job does not block the HTTP request. The response returns **202 Accepted** if the queue
accepted the work and **503 Service Unavailable** when the queue is full or shutting down, so
callers can shed load instead of waiting.

## How the queue behaves

- The queue is a bounded channel (`Capacity`, default 1,024) drained by `WorkerCount` hosted
  workers (default 1). `EnqueueAsync` returns `false` instead of blocking when the capacity is
  full or the host is stopping.
- Each work item runs in its own DI scope. Scoped services behave as they do in a request; resolve
  them from the `scoped` provider passed to the callback, not from the request scope.
- A job that throws is counted as failed and does not stop the worker loop. Retries with
  `MaxAttempts` and `RetryDelay` run each attempt in a fresh DI scope.
- `EnqueueAsync` with `ElsieJobOptions` returns `true` once the delayed job is accepted; the delay
  is a background timer, not a blocked worker.
- `ScheduleRecurring(name, interval, work)` re-enqueues itself after each run.
  `ScheduleCron(name, expression, work)` uses a five-field cron expression (`*`, `*/n`, `a-b`,
  `a-b/n`, comma lists; day-of-week 0 or 7 is Sunday).
- `ScheduleRecurring` and `ScheduleCron` ignore duplicate names.
- The queue is **in-memory**. Jobs are not persisted and do not survive a process restart, and each
  server has its own workers. For durable work across restarts or servers, use a real queue or
  outbox pattern instead of this in-memory queue.
- `StopAsync` drains accepted work before shutdown.
- Monitoring comes from `ElsieBackgroundQueue.Count`, `Processed`, and `Failed`; inject the
  concrete `ElsieBackgroundQueue` to expose those counters on an internal endpoint.

`AddElsieBackgroundJobs(...)` registers the queue and the hosted workers. `.BackgroundJobs(...)`
is the fluent shorthand. There is no built-in dashboard; log failures in your job callback or wrap
the work in a service that records them.

## Scheduling at startup

The example schedules jobs in the module constructor. Modules are singletons created during app
startup, before hosted services run and before requests are accepted, so the queue exists and the
schedules are registered before workers start draining. If you prefer, schedule from your own
`IHostedService` instead.

## Next

Continue to [Realtime](realtime.md). Reference page:
[background-jobs-and-localization.md](../background-jobs-and-localization.md) (also covers
localization).
