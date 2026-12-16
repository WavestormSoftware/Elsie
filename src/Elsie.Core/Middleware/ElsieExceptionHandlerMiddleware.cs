using System.Diagnostics;

namespace Elsie.Middleware;

/// <summary>
/// Terminal exception-handler middleware: catches exceptions thrown by downstream middleware and
/// route handlers and maps them. <see cref="ElsieRequestException"/> becomes a problem result;
/// other exceptions go through <see cref="ElsieOptions.ExceptionHandler"/> (default: safe 500),
/// rethrowing when the handler is null. Register it **first** (outermost) in the app pipeline so
/// it wraps everything downstream — <see cref="ElsieServiceCollectionExtensions.AddElsie(Microsoft.Extensions.DependencyInjection.IServiceCollection, Action{ElsieOptions}?)"/>
/// does this automatically.
/// </summary>
public sealed class ElsieExceptionHandlerMiddleware : IElsieMiddleware
{
    private readonly ElsieOptions _options;

    /// <summary>Create the middleware over the app's <see cref="ElsieOptions"/>.</summary>
    public ElsieExceptionHandlerMiddleware(ElsieOptions options)
    {
        _options = options ?? throw new ArgumentNullException(nameof(options));
    }

    /// <inheritdoc />
    public Task InvokeAsync(ElsieContext context, ElsieMiddlewareDelegate next)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(next);

        Task task;
        try
        {
            task = next(context);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return HandleSynchronousException(context, ex);
        }

        if (task.IsCompletedSuccessfully)
        {
            // Synchronous handlers and middleware: pass the completed task through with no
            // async state machine allocation.
            return task;
        }

        return AwaitAndHandleAsync(context, task);
    }

    private async Task AwaitAndHandleAsync(ElsieContext context, Task task)
    {
        try
        {
            await task.ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            RecordException(Activity.Current, ex);
            if (TryBuildExceptionResult(context, ex))
            {
                return;
            }

            if (_options.ExceptionHandler is not null)
            {
                context.Result = await _options.ExceptionHandler(context, ex, context.DispatchCancellationToken)
                    .ConfigureAwait(false);
                return;
            }

            throw;
        }
    }

    private Task HandleSynchronousException(ElsieContext context, Exception ex)
    {
        RecordException(Activity.Current, ex);
        if (TryBuildExceptionResult(context, ex))
        {
            return Task.CompletedTask;
        }

        if (_options.ExceptionHandler is not null)
        {
            return InvokeCustomHandlerAsync(context, ex);
        }

        System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(ex).Throw();
        return Task.FromException(ex);
    }

    private bool TryBuildExceptionResult(ElsieContext context, Exception ex)
    {
        if (ex is ElsieRequestException protocol)
        {
            context.Result = ElsieResult.Problem(protocol.StatusCode, protocol.Title, protocol.Message);
            return true;
        }

        // Response-header CR/LF injection attempts are protocol/client errors, not server
        // faults — reject with a 400 (the injection stays blocked by ElsieHeaders).
        if (ex is ElsieHeaderValidationException headerValidation)
        {
            context.Result = ElsieResult.Problem(400, "Bad Request", headerValidation.Message);
            return true;
        }

        return false;
    }

    private async Task InvokeCustomHandlerAsync(ElsieContext context, Exception ex)
    {
        context.Result = await _options.ExceptionHandler!(context, ex, context.DispatchCancellationToken)
            .ConfigureAwait(false);
    }

    private static void RecordException(Activity? activity, Exception ex)
    {
        if (activity is null)
        {
            return;
        }

        activity.SetStatus(ActivityStatusCode.Error, ex.Message);
        activity.AddEvent(new ActivityEvent("exception", tags: new ActivityTagsCollection
        {
            ["exception.type"] = ex.GetType().FullName ?? ex.GetType().Name,
            ["exception.message"] = ex.Message,
            ["exception.stacktrace"] = ex.ToString()
        }));
    }
}
