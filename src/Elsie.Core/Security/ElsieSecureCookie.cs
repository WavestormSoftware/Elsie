using System.Text.Json;

namespace Elsie.Security;

/// <summary>Outcome of reading a value written by <see cref="ElsieSecureCookie"/>.</summary>
public enum ElsieCookieReadStatus
{
    /// <summary>The success value.</summary>
    Success = 0,
    /// <summary>The missing value.</summary>
    Missing = 1,
    /// <summary>The malformed value.</summary>
    Malformed = 2,
    /// <summary>The tampered value.</summary>
    Tampered = 3,
    /// <summary>The expired value.</summary>
    Expired = 4,
    /// <summary>The purpose mismatch value.</summary>
    PurposeMismatch = 5
}

/// <summary>Result of <see cref="ElsieSecureCookie.Read"/>; failures carry no exception.</summary>
public readonly record struct ElsieCookieReadResult(ElsieCookieReadStatus Status, string? Value)
{
    /// <summary>Gets a value indicating whether succeeded is enabled.</summary>
    public bool Succeeded => Status == ElsieCookieReadStatus.Success;

    /// <summary>Fail.</summary>
    public static ElsieCookieReadResult Fail(ElsieCookieReadStatus status) => new(status, null);
}

/// <summary>
/// Writes and reads tamper-resistant cookie values over <see cref="IElsieDataProtector"/>:
/// authenticated encryption by default, or an HMAC-signed payload when <c>encrypt</c> is false.
/// Values are bound to a purpose string and an expiry. Failures return a status instead of throwing.
/// </summary>
public sealed class ElsieSecureCookie
{
    private const string EncryptedPrefix = "c1.";
    private const string SignedPrefix = "s1.";
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private readonly IElsieDataProtector _protector;
    private readonly TimeProvider _timeProvider;

    /// <summary>Initializes a new instance of the ElsieSecureCookie class.</summary>
    public ElsieSecureCookie(IElsieDataProtector protector, TimeProvider? timeProvider = null)
    {
        _protector = protector ?? throw new ArgumentNullException(nameof(protector));
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    /// <summary>
    /// Protect <paramref name="value"/> for a cookie. Defaults to authenticated encryption; pass
    /// <paramref name="encrypt"/> false for an HMAC-signed (readable) value. The purpose prevents
    /// a cookie issued for one feature from being accepted by another.
    /// </summary>
    public string Write(string value, string purpose, TimeSpan lifetime, bool encrypt = true)
    {
        ArgumentNullException.ThrowIfNull(value);
        ArgumentException.ThrowIfNullOrWhiteSpace(purpose);
        if (lifetime <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(lifetime), "Cookie lifetime must be positive.");
        }

        var expires = _timeProvider.GetUtcNow().Add(lifetime);
        var payload = JsonSerializer.Serialize(
            new CookiePayload
            {
                Version = 1,
                Purpose = purpose,
                Expires = expires.ToUnixTimeMilliseconds(),
                Value = value
            },
            JsonOptions);

        if (encrypt)
        {
            return EncryptedPrefix + _protector.Protect(payload);
        }

        if (_protector is not IElsieDataSigner signer)
        {
            throw new NotSupportedException(
                "Signed-only cookies require an IElsieDataProtector that also implements IElsieDataSigner " +
                "(the built-in ElsieDataProtector does).");
        }

        return SignedPrefix + signer.Sign(payload);
    }

    /// <summary>
    /// Read and validate a cookie written by <see cref="Write"/>. Never throws for missing,
    /// malformed, tampered, expired or purpose-mismatched values.
    /// </summary>
    public ElsieCookieReadResult Read(string? cookieValue, string purpose)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(purpose);
        if (string.IsNullOrEmpty(cookieValue))
        {
            return ElsieCookieReadResult.Fail(ElsieCookieReadStatus.Missing);
        }

        string json;
        if (cookieValue.StartsWith(EncryptedPrefix, StringComparison.Ordinal))
        {
            if (!_protector.TryUnprotect(cookieValue[EncryptedPrefix.Length..], out var plaintext)
                || plaintext is null)
            {
                return ElsieCookieReadResult.Fail(ElsieCookieReadStatus.Tampered);
            }

            json = plaintext;
        }
        else if (cookieValue.StartsWith(SignedPrefix, StringComparison.Ordinal))
        {
            if (_protector is not IElsieDataSigner signer
                || !signer.TryVerify(cookieValue[SignedPrefix.Length..], out var plaintext)
                || plaintext is null)
            {
                return ElsieCookieReadResult.Fail(ElsieCookieReadStatus.Tampered);
            }

            json = plaintext;
        }
        else
        {
            return ElsieCookieReadResult.Fail(ElsieCookieReadStatus.Malformed);
        }

        CookiePayload? payload;
        try
        {
            payload = JsonSerializer.Deserialize<CookiePayload>(json, JsonOptions);
        }
        catch (JsonException)
        {
            return ElsieCookieReadResult.Fail(ElsieCookieReadStatus.Malformed);
        }

        if (payload is null || payload.Version != 1 || payload.Value is null)
        {
            return ElsieCookieReadResult.Fail(ElsieCookieReadStatus.Malformed);
        }

        if (!string.Equals(payload.Purpose, purpose, StringComparison.Ordinal))
        {
            return ElsieCookieReadResult.Fail(ElsieCookieReadStatus.PurposeMismatch);
        }

        if (payload.Expires <= _timeProvider.GetUtcNow().ToUnixTimeMilliseconds())
        {
            return ElsieCookieReadResult.Fail(ElsieCookieReadStatus.Expired);
        }

        return new ElsieCookieReadResult(ElsieCookieReadStatus.Success, payload.Value);
    }

    private sealed class CookiePayload
    {
        public int Version { get; set; }
        public string? Purpose { get; set; }
        public long Expires { get; set; }
        public string? Value { get; set; }
    }
}
