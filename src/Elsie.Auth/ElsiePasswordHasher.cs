using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Elsie.Auth;

/// <summary>Configuration for <see cref="ElsiePasswordHasher"/>.</summary>
public sealed class ElsiePasswordHasherOptions
{
    /// <summary>Default PBKDF2-HMAC-SHA256 work factor (OWASP 2023+ recommendation).</summary>
    public const int DefaultIterations = 600_000;

    /// <summary>PBKDF2 iteration count. Defaults to 600,000.</summary>
    public int Iterations { get; set; } = DefaultIterations;

    /// <summary>Random salt length in bytes. Defaults to 16 (128-bit).</summary>
    public int SaltSize { get; set; } = 16;

    /// <summary>Derived hash length in bytes. Defaults to 32 (256-bit).</summary>
    public int HashSize { get; set; } = 32;

    internal void Validate()
    {
        if (Iterations < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(Iterations), "Iterations must be positive.");
        }

        if (SaltSize is < 8 or > 1024)
        {
            throw new ArgumentOutOfRangeException(nameof(SaltSize), "SaltSize must be between 8 and 1024 bytes.");
        }

        if (HashSize is < 16 or > 1024)
        {
            throw new ArgumentOutOfRangeException(nameof(HashSize), "HashSize must be between 16 and 1024 bytes.");
        }
    }
}

/// <summary>
/// Versioned PBKDF2-HMAC-SHA256 password hasher with per-password random salts, a constant-time
/// compare path, rehash detection and a dummy verify for unknown users. No external dependencies.
/// </summary>
public sealed class ElsiePasswordHasher
{
    /// <summary>Current encoded hash prefix/version.</summary>
    public const string FormatPrefix = "Elsie.PBKDF2-SHA256.v1";

    private const int MaxAcceptedIterations = 10_000_000;
    private static readonly byte[] DummySalt = Encoding.UTF8.GetBytes("elsie-dummy-salt!!");

    private readonly ElsiePasswordHasherOptions _options;

    /// <summary>Initializes a new instance of the ElsiePasswordHasher class.</summary>
    public ElsiePasswordHasher()
        : this(new ElsiePasswordHasherOptions())
    {
    }

    /// <summary>Initializes a new instance of the ElsiePasswordHasher class.</summary>
    public ElsiePasswordHasher(ElsiePasswordHasherOptions? options)
    {
        _options = options ?? new ElsiePasswordHasherOptions();
        _options.Validate();
    }

    /// <summary>Configured work factor (iterations).</summary>
    public int Iterations => _options.Iterations;

    /// <summary>Hash <paramref name="password"/> with a fresh random salt.</summary>
    public string Hash(string password)
    {
        ArgumentNullException.ThrowIfNull(password);
        var salt = RandomNumberGenerator.GetBytes(_options.SaltSize);
        var hash = Derive(password, salt, _options.Iterations, _options.HashSize);
        return string.Join(
            '$',
            FormatPrefix,
            _options.Iterations.ToString(CultureInfo.InvariantCulture),
            Base64UrlEncode(salt),
            Base64UrlEncode(hash));
    }

    /// <summary>Verify <paramref name="password"/> against an encoded hash in constant time.</summary>
    public bool Verify(string password, string? encodedHash) => Verify(password, encodedHash, out _);

    /// <summary>
    /// Verify <paramref name="password"/> against <paramref name="encodedHash"/>. Returns false
    /// (without throwing) for malformed, tampered or unknown formats. When verification succeeds,
    /// <paramref name="needsRehash"/> is true if the stored hash uses weaker parameters than the
    /// current configuration.
    /// </summary>
    public bool Verify(string password, string? encodedHash, out bool needsRehash)
    {
        ArgumentNullException.ThrowIfNull(password);
        needsRehash = false;

        if (!TryParse(encodedHash, out var iterations, out var salt, out var expected))
        {
            VerifyDummy(password);
            return false;
        }

        var actual = Derive(password, salt, iterations, expected.Length);
        var ok = CryptographicOperations.FixedTimeEquals(actual, expected);
        if (ok)
        {
            needsRehash = iterations < _options.Iterations
                || salt.Length != _options.SaltSize
                || expected.Length != _options.HashSize;
        }

        return ok;
    }

    /// <summary>
    /// True when <paramref name="encodedHash"/> is well-formed and was produced with weaker
    /// parameters than the current configuration (lower iteration count or different salt/hash
    /// sizes). Malformed and unknown formats return false.
    /// </summary>
    public bool NeedsRehash(string? encodedHash)
    {
        if (!TryParse(encodedHash, out var iterations, out var salt, out var expected))
        {
            return false;
        }

        return iterations < _options.Iterations
            || salt.Length != _options.SaltSize
            || expected.Length != _options.HashSize;
    }

    /// <summary>
    /// Run the same PBKDF2 work as a real verification against a dummy hash. Call this when the
    /// user does not exist so unknown-account and wrong-password requests take similar time.
    /// </summary>
    public void VerifyDummy(string password)
    {
        ArgumentNullException.ThrowIfNull(password);
        var derived = Derive(password, DummySalt, _options.Iterations, _options.HashSize);
        var expected = new byte[derived.Length];
        _ = CryptographicOperations.FixedTimeEquals(derived, expected);
    }

    private static byte[] Derive(string password, byte[] salt, int iterations, int length)
    {
        var passwordBytes = Encoding.UTF8.GetBytes(password);
        return Rfc2898DeriveBytes.Pbkdf2(passwordBytes, salt, iterations, HashAlgorithmName.SHA256, length);
    }

    private static bool TryParse(string? encoded, out int iterations, out byte[] salt, out byte[] hash)
    {
        iterations = 0;
        salt = [];
        hash = [];
        if (string.IsNullOrEmpty(encoded))
        {
            return false;
        }

        var parts = encoded.Split('$');
        if (parts.Length != 4 || !string.Equals(parts[0], FormatPrefix, StringComparison.Ordinal))
        {
            return false;
        }

        if (!int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out iterations)
            || iterations < 1
            || iterations > MaxAcceptedIterations)
        {
            return false;
        }

        if (!TryBase64UrlDecode(parts[2], out salt) || salt.Length is < 8 or > 1024)
        {
            return false;
        }

        if (!TryBase64UrlDecode(parts[3], out hash) || hash.Length is < 16 or > 1024)
        {
            return false;
        }

        return true;
    }

    private static string Base64UrlEncode(ReadOnlySpan<byte> data) =>
        Convert.ToBase64String(data).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static bool TryBase64UrlDecode(string value, out byte[] data)
    {
        data = [];
        if (value.Length == 0 || value.Length % 4 == 1)
        {
            return false;
        }

        foreach (var c in value)
        {
            if (!(c is >= 'A' and <= 'Z' or >= 'a' and <= 'z' or >= '0' and <= '9' or '-' or '_'))
            {
                return false;
            }
        }

        var s = value.Replace('-', '+').Replace('_', '/');
        if (s.Length % 4 != 0)
        {
            s = s.PadRight(s.Length + (4 - (s.Length % 4)), '=');
        }

        try
        {
            data = Convert.FromBase64String(s);
            return true;
        }
        catch (FormatException)
        {
            return false;
        }
    }
}
