namespace Elsie;

/// <summary>SameSite attribute for <c>Set-Cookie</c>.</summary>
public enum ElsieSameSite
{
    /// <summary>The unspecified value.</summary>
    Unspecified = 0,
    /// <summary>The none value.</summary>
    None = 1,
    /// <summary>The lax value.</summary>
    Lax = 2,
    /// <summary>The strict value.</summary>
    Strict = 3
}

/// <summary>Options for <see cref="ElsieResponse.SetCookie"/>.</summary>
public sealed class ElsieCookieOptions
{
    /// <summary>Gets or sets the path.</summary>
    public string? Path { get; set; } = "/";
    /// <summary>Gets or sets the domain.</summary>
    public string? Domain { get; set; }
    /// <summary>Gets or sets a value indicating whether http only is enabled.</summary>
    public bool HttpOnly { get; set; } = true;
    /// <summary>
    /// Emit <c>Secure</c> on the cookie. Defaults to <b>true</b>; set false only for plain-HTTP
    /// local development.
    /// </summary>
    public bool Secure { get; set; } = true;
    /// <summary>Gets or sets the same site.</summary>
    public ElsieSameSite SameSite { get; set; } = ElsieSameSite.Lax;
    /// <summary>Gets or sets the expires.</summary>
    public DateTimeOffset? Expires { get; set; }
    /// <summary>Gets or sets the maximum age.</summary>
    public TimeSpan? MaxAge { get; set; }
}

internal static class ElsieCookieFormatter
{
    public static string FormatSetCookie(string name, string value, ElsieCookieOptions? options)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(value);
        options ??= new ElsieCookieOptions();
        ValidateCookieName(name);
        ValidateCookieAttribute(options.Path, nameof(options.Path));
        ValidateCookieAttribute(options.Domain, nameof(options.Domain));
        ValidatePrefix(name, options);

        // RFC 6265bis §4.1.2.7: SameSite=None is only valid together with Secure.
        if (options.SameSite == ElsieSameSite.None && !options.Secure)
        {
            throw new ArgumentException("SameSite=None requires Secure.", nameof(options));
        }

        // name=value; Path=/; ...
        var sb = new System.Text.StringBuilder();
        sb.Append(name);
        sb.Append('=');
        sb.Append(Uri.EscapeDataString(value));

        if (!string.IsNullOrEmpty(options.Path))
        {
            sb.Append("; Path=").Append(options.Path);
        }

        if (!string.IsNullOrEmpty(options.Domain))
        {
            sb.Append("; Domain=").Append(options.Domain);
        }

        if (options.Expires is { } expires)
        {
            sb.Append("; Expires=").Append(expires.UtcDateTime.ToString("R", System.Globalization.CultureInfo.InvariantCulture));
        }

        if (options.MaxAge is { } maxAge)
        {
            sb.Append("; Max-Age=").Append(((long)maxAge.TotalSeconds).ToString(System.Globalization.CultureInfo.InvariantCulture));
        }

        if (options.HttpOnly)
        {
            sb.Append("; HttpOnly");
        }

        if (options.Secure)
        {
            sb.Append("; Secure");
        }

        switch (options.SameSite)
        {
            case ElsieSameSite.None:
                sb.Append("; SameSite=None");
                break;
            case ElsieSameSite.Lax:
                sb.Append("; SameSite=Lax");
                break;
            case ElsieSameSite.Strict:
                sb.Append("; SameSite=Strict");
                break;
        }

        return sb.ToString();
    }

    public static string FormatDeleteCookie(string name, ElsieCookieOptions? options)
    {
        options ??= new ElsieCookieOptions();
        // Deletion: empty value + past Expires + Max-Age=0
        var delete = new ElsieCookieOptions
        {
            Path = options.Path ?? "/",
            Domain = options.Domain,
            Secure = options.Secure,
            HttpOnly = options.HttpOnly,
            SameSite = options.SameSite,
            Expires = DateTimeOffset.UnixEpoch,
            MaxAge = TimeSpan.Zero
        };
        return FormatSetCookie(name, string.Empty, delete);
    }
    /// <summary>RFC 9110 token characters (cookie-name = token, RFC 6265bis §4.1.1).</summary>
    private static void ValidateCookieName(string name)
    {
        foreach (var c in name)
        {
            if (!IsTokenChar(c))
            {
                throw new ArgumentException("Cookie name contains invalid characters.", nameof(name));
            }
        }
    }

    private static bool IsTokenChar(char c) =>
        char.IsAsciiLetterOrDigit(c) || c is '!' or '#' or '$' or '%' or '&' or '\'' or '*' or '+' or '-' or '.' or '^' or '_' or '`' or '|' or '~';

    /// <summary>RFC 6265bis §4.1.3 cookie prefixes.</summary>
    private static void ValidatePrefix(string name, ElsieCookieOptions options)
    {
        if (name.StartsWith("__Secure-", StringComparison.Ordinal) && !options.Secure)
        {
            throw new ArgumentException("Cookies with the __Secure- prefix require Secure.", nameof(options));
        }

        if (name.StartsWith("__Host-", StringComparison.Ordinal))
        {
            if (!options.Secure)
            {
                throw new ArgumentException("Cookies with the __Host- prefix require Secure.", nameof(options));
            }

            if (!string.Equals(options.Path, "/", StringComparison.Ordinal))
            {
                throw new ArgumentException("Cookies with the __Host- prefix require Path=/.", nameof(options));
            }

            if (!string.IsNullOrEmpty(options.Domain))
            {
                throw new ArgumentException("Cookies with the __Host- prefix must not set Domain.", nameof(options));
            }
        }
    }

    private static void ValidateCookieAttribute(string? value, string paramName)
    {
        if (string.IsNullOrEmpty(value))
        {
            return;
        }

        foreach (var c in value)
        {
            if (c is '\r' or '\n' or '\0' or ';')
            {
                throw new ArgumentException("Cookie attribute contains invalid characters.", paramName);
            }
        }
    }
}

