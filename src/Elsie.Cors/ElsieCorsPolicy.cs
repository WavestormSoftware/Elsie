namespace Elsie.Cors;

/// <summary>CORS policy: origins, methods, headers, credentials, max-age.</summary>
public sealed class ElsieCorsPolicy
{
    private readonly HashSet<string> _origins = new(StringComparer.Ordinal);
    private readonly HashSet<string> _methods = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _headers = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _exposedHeaders = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Gets or sets a value indicating whether any origin.</summary>
    public bool AllowAnyOrigin { get; private set; }
    /// <summary>Gets or sets a value indicating whether any method.</summary>
    public bool AllowAnyMethod { get; private set; }
    /// <summary>Gets or sets a value indicating whether any header.</summary>
    public bool AllowAnyHeader { get; private set; }
    /// <summary>Gets or sets a value indicating whether supports credentials is enabled.</summary>
    public bool SupportsCredentials { get; private set; }
    /// <summary>Gets or sets the preflight max age.</summary>
    public TimeSpan? PreflightMaxAge { get; private set; }

    /// <summary>Gets the origins.</summary>
    public IReadOnlyCollection<string> Origins => _origins;
    /// <summary>Gets the methods.</summary>
    public IReadOnlyCollection<string> Methods => _methods;
    /// <summary>Gets the headers.</summary>
    public IReadOnlyCollection<string> Headers => _headers;
    /// <summary>Gets the exposed headers.</summary>
    public IReadOnlyCollection<string> ExposedHeaders => _exposedHeaders;

    /// <summary>Allow origin.</summary>
    public ElsieCorsPolicy AllowOrigin(string origin)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(origin);
        if (origin == "*")
        {
            AllowAnyOrigin = true;
            _origins.Clear();
        }
        else
        {
            AllowAnyOrigin = false;
            _origins.Add(origin);
        }

        return this;
    }

    /// <summary>Allow origins.</summary>
    public ElsieCorsPolicy AllowOrigins(params string[] origins)
    {
        ArgumentNullException.ThrowIfNull(origins);
        foreach (var origin in origins)
        {
            AllowOrigin(origin);
        }

        return this;
    }

    /// <summary>Allow method.</summary>
    public ElsieCorsPolicy AllowMethod(string method)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(method);
        if (method == "*")
        {
            AllowAnyMethod = true;
            _methods.Clear();
        }
        else
        {
            AllowAnyMethod = false;
            _methods.Add(method.ToUpperInvariant());
        }

        return this;
    }

    /// <summary>Allow methods.</summary>
    public ElsieCorsPolicy AllowMethods(params string[] methods)
    {
        ArgumentNullException.ThrowIfNull(methods);
        foreach (var method in methods)
        {
            AllowMethod(method);
        }

        return this;
    }

    /// <summary>Allow header.</summary>
    public ElsieCorsPolicy AllowHeader(string header)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(header);
        if (header == "*")
        {
            AllowAnyHeader = true;
            _headers.Clear();
        }
        else
        {
            AllowAnyHeader = false;
            _headers.Add(header);
        }

        return this;
    }

    /// <summary>Allow headers.</summary>
    public ElsieCorsPolicy AllowHeaders(params string[] headers)
    {
        ArgumentNullException.ThrowIfNull(headers);
        foreach (var header in headers)
        {
            AllowHeader(header);
        }

        return this;
    }

    /// <summary>With exposed headers.</summary>
    public ElsieCorsPolicy WithExposedHeaders(params string[] headers)
    {
        ArgumentNullException.ThrowIfNull(headers);
        foreach (var header in headers)
        {
            if (!string.IsNullOrWhiteSpace(header))
            {
                _exposedHeaders.Add(header);
            }
        }

        return this;
    }

    /// <summary>Allow credentials.</summary>
    public ElsieCorsPolicy AllowCredentials()
    {
        SupportsCredentials = true;
        return this;
    }

    /// <summary>Sets preflight max age.</summary>
    public ElsieCorsPolicy SetPreflightMaxAge(TimeSpan maxAge)
    {
        if (maxAge < TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(maxAge));
        }

        PreflightMaxAge = maxAge;
        return this;
    }

    internal ElsieCorsPolicy Clone()
    {
        var clone = new ElsieCorsPolicy();
        clone.AllowAnyOrigin = AllowAnyOrigin;
        clone.AllowAnyMethod = AllowAnyMethod;
        clone.AllowAnyHeader = AllowAnyHeader;
        clone.SupportsCredentials = SupportsCredentials;
        clone.PreflightMaxAge = PreflightMaxAge;
        foreach (var origin in _origins)
        {
            clone._origins.Add(origin);
        }

        foreach (var method in _methods)
        {
            clone._methods.Add(method);
        }

        foreach (var header in _headers)
        {
            clone._headers.Add(header);
        }

        foreach (var header in _exposedHeaders)
        {
            clone._exposedHeaders.Add(header);
        }

        return clone;
    }

    /// <summary>Applies a config-defined policy definition onto this policy.</summary>
    internal ElsieCorsPolicy ApplyConfig(ElsieCorsPolicyConfiguration config)
    {
        ArgumentNullException.ThrowIfNull(config);
        AllowAnyOrigin = false;
        AllowAnyMethod = false;
        AllowAnyHeader = false;
        SupportsCredentials = false;
        PreflightMaxAge = null;
        _origins.Clear();
        _methods.Clear();
        _headers.Clear();
        _exposedHeaders.Clear();

        if (config.AllowAnyOrigin)
        {
            AllowOrigin("*");
        }
        else
        {
            AllowOrigins(config.Origins);
        }

        if (config.AllowAnyMethod)
        {
            AllowMethod("*");
        }
        else
        {
            AllowMethods(config.Methods);
        }

        if (config.AllowAnyHeader)
        {
            AllowHeader("*");
        }
        else
        {
            AllowHeaders(config.Headers);
        }

        WithExposedHeaders(config.ExposedHeaders);
        if (config.AllowCredentials)
        {
            AllowCredentials();
        }

        if (config.PreflightMaxAge is { } maxAge)
        {
            SetPreflightMaxAge(maxAge);
        }

        return this;
    }

    internal bool IsOriginAllowed(string origin)
    {
        if (string.IsNullOrEmpty(origin))
        {
            return false;
        }

        return AllowAnyOrigin || _origins.Contains(origin);
    }
}
