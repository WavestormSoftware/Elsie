namespace Elsie;

/// <summary>
/// Mutable response bag for middleware and handlers (headers + cookies + trailers).
/// Final status/body come from <see cref="ElsieResult"/>; cookies are appended as
/// <c>Set-Cookie</c> and trailers flow to HTTP/2 / HTTP/3 transports at bake.
/// </summary>
public sealed class ElsieResponse
{
    private ElsieHeaders? _headers;
    private List<string>? _setCookies;
    private List<KeyValuePair<string, string>>? _trailers;
    private List<string>? _earlyHints;

    /// <summary>Gets the headers.</summary>
    public ElsieHeaders Headers => _headers ??= new();

    internal ElsieHeaders? HeaderBag => _headers;

    /// <summary>Pending <c>Set-Cookie</c> header values (appended at bake after result headers).</summary>
    public IReadOnlyList<string> SetCookies => _setCookies ?? (IReadOnlyList<string>)Array.Empty<string>();

    /// <summary>
    /// Pending <c>103 Early Hints</c> <c>Link</c> header values, drained by the transport writers
    /// before the final response. Populated by <see cref="ElsieContext.SendEarlyHints"/>.
    /// </summary>
    public IReadOnlyList<string> EarlyHints => _earlyHints ?? (IReadOnlyList<string>)Array.Empty<string>();

    /// <summary>Record a <c>103 Early Hints</c> Link value (repeatable).</summary>
    public ElsieResponse AddEarlyHint(string link)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(link);
        (_earlyHints ??= []).Add(link);
        return this;
    }

    /// <summary>
    /// HTTP/2 / HTTP/3 response trailers (sent in a trailing HEADERS frame after the body,
    /// e.g. <c>grpc-status</c>). Ignored by HTTP/1.1.
    /// </summary>
    public IReadOnlyList<KeyValuePair<string, string>> Trailers =>
        _trailers ?? (IReadOnlyList<KeyValuePair<string, string>>)Array.Empty<KeyValuePair<string, string>>();

    /// <summary>Sets cookie.</summary>
    public void SetCookie(string name, string value, ElsieCookieOptions? options = null)
    {
        (_setCookies ??= []).Add(ElsieCookieFormatter.FormatSetCookie(name, value, options));
    }

    /// <summary>Delete cookie.</summary>
    public void DeleteCookie(string name, ElsieCookieOptions? options = null)
    {
        (_setCookies ??= []).Add(ElsieCookieFormatter.FormatDeleteCookie(name, options));
    }

    /// <summary>Add a response trailer (delivered after the body on HTTP/2 / HTTP/3).</summary>
    public ElsieResponse AddTrailer(string name, string value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(value);
        (_trailers ??= []).Add(new KeyValuePair<string, string>(name, value));
        return this;
    }
}
