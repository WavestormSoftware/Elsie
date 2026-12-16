namespace Elsie;

/// <summary>
/// Protocol-level request failure (body idle timeout, payload too large, truncated body).
/// Mapped to an HTTP problem response by the dispatcher.
/// </summary>
public sealed class ElsieRequestException : Exception
{
    /// <summary>Initializes a new instance of the ElsieRequestException class.</summary>
    public ElsieRequestException(int statusCode, string message)
        : base(message)
    {
        if (statusCode < 400 || statusCode > 599)
        {
            throw new ArgumentOutOfRangeException(nameof(statusCode), statusCode, "Expected 4xx/5xx.");
        }

        StatusCode = statusCode;
    }

    /// <summary>Gets the HTTP status code.</summary>
    public int StatusCode { get; }

    /// <summary>Gets the title.</summary>
    public string Title => StatusCode switch
    {
        408 => "Request Timeout",
        413 => "Payload Too Large",
        400 => "Bad Request",
        _ => "Request Error"
    };
}
