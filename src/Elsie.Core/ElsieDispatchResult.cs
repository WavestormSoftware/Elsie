namespace Elsie;

/// <summary>Values for dispatch status.</summary>
public enum ElsieDispatchStatus
{
    /// <summary>The handled value.</summary>
    Handled = 0,
    /// <summary>The not found value.</summary>
    NotFound = 1,
    /// <summary>The method not allowed value.</summary>
    MethodNotAllowed = 2,
    /// <summary>The not implemented value.</summary>
    NotImplemented = 3
}

/// <summary>
/// Outcome of dispatching a request through Elsie routing and pipelines.
/// </summary>
public sealed class ElsieDispatchResult
{
    private ElsieDispatchResult(
        ElsieDispatchStatus status,
        ElsieResult? result,
        ElsieResponse? response,
        IReadOnlyList<string>? allowedMethods)
    {
        Status = status;
        Result = result;
        Response = response;
        AllowedMethods = allowedMethods ?? Array.Empty<string>();
    }

    /// <summary>Gets the status.</summary>
    public ElsieDispatchStatus Status { get; }
    /// <summary>Gets the result.</summary>
    public ElsieResult? Result { get; }
    /// <summary>Gets the response.</summary>
    public ElsieResponse? Response { get; }
    /// <summary>Gets the allowed methods.</summary>
    public IReadOnlyList<string> AllowedMethods { get; }

    /// <summary>Handled.</summary>
    public static ElsieDispatchResult Handled(ElsieResult result, ElsieResponse response)
    {
        ArgumentNullException.ThrowIfNull(result);
        ArgumentNullException.ThrowIfNull(response);
        return new(ElsieDispatchStatus.Handled, result, response, allowedMethods: null);
    }

    /// <summary>Not found.</summary>
    public static ElsieDispatchResult NotFound() =>
        new(ElsieDispatchStatus.NotFound, result: null, response: null, allowedMethods: null);

    /// <summary>Method not allowed.</summary>
    public static ElsieDispatchResult MethodNotAllowed(IReadOnlyList<string> allowedMethods)
    {
        ArgumentNullException.ThrowIfNull(allowedMethods);
        return new(ElsieDispatchStatus.MethodNotAllowed, result: null, response: null, allowedMethods);
    }

    /// <summary>Not implemented.</summary>
    public static ElsieDispatchResult NotImplemented() =>
        new(ElsieDispatchStatus.NotImplemented, result: null, response: null, allowedMethods: null);
}
