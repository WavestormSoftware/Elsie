namespace Elsie;

/// <summary>
/// Outcome of binding a request value (JSON body, etc.).
/// </summary>
public readonly struct ElsieBindResult<T>
{
    private ElsieBindResult(T? value, ElsieResult? error, bool isSuccess)
    {
        Value = value;
        Error = error;
        IsSuccess = isSuccess;
    }

    /// <summary>Gets a value indicating whether the operation succeeded.</summary>
    public bool IsSuccess { get; }
    /// <summary>Gets the value.</summary>
    public T? Value { get; }
    /// <summary>Gets the error.</summary>
    public ElsieResult? Error { get; }

    /// <summary>Success.</summary>
    public static ElsieBindResult<T> Success(T value) => new(value, error: null, isSuccess: true);

    /// <summary>Fail.</summary>
    public static ElsieBindResult<T> Fail(ElsieResult error)
    {
        ArgumentNullException.ThrowIfNull(error);
        return new(default, error, isSuccess: false);
    }
}
