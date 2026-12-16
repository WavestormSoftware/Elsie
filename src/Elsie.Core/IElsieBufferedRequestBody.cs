namespace Elsie;

/// <summary>
/// Internal bridge for host body streams that already hold the complete request body in memory.
/// </summary>
internal interface IElsieBufferedRequestBody
{
    /// <summary>
    /// Take the fully buffered body bytes and mark the stream consumed, or return false when
    /// the body is not complete in memory (callers fall back to reading the stream).
    /// </summary>
    bool TryTakeBufferedBody(out byte[] body);
}
