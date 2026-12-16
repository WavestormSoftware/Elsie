using Elsie.Endpoints;
using Elsie.Middleware;
using Elsie.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Elsie;

/// <summary>An API version (<c>major.minor</c>), parsed from <c>1</c>, <c>1.0</c>, <c>v1</c> or <c>v1.0</c>.</summary>
public readonly record struct ElsieApiVersion(int Major, int Minor) : IComparable<ElsieApiVersion>
{
    /// <summary>Parses .</summary>
    public static ElsieApiVersion Parse(string value)
    {
        if (!TryParse(value, out var version))
        {
            throw new FormatException($"'{value}' is not a valid API version.");
        }

        return version;
    }

    /// <summary>Tries to parse.</summary>
    public static bool TryParse(string? value, out ElsieApiVersion version)
    {
        version = default;
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        var text = value.Trim();
        if (text.StartsWith('v') || text.StartsWith('V'))
        {
            text = text[1..];
        }

        var dot = text.IndexOf('.');
        var majorText = dot < 0 ? text : text[..dot];
        var minorText = dot < 0 ? "0" : text[(dot + 1)..];
        if (!int.TryParse(majorText, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var major) ||
            !int.TryParse(minorText, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var minor))
        {
            return false;
        }

        version = new ElsieApiVersion(major, minor);
        return true;
    }

    /// <summary>Compares this value with another value.</summary>
    public int CompareTo(ElsieApiVersion other) =>
        Major != other.Major ? Major.CompareTo(other.Major) : Minor.CompareTo(other.Minor);

    /// <summary>Returns a string representation of the value.</summary>
    public override string ToString() => $"{Major}.{Minor}";
}

/// <summary>Configuration for <see cref="ElsieApiVersioningMiddleware"/>.</summary>
public sealed class ElsieApiVersioningOptions
{
    /// <summary>Request header carrying the version (default <c>X-Api-Version</c>).</summary>
    public string HeaderName { get; set; } = "X-Api-Version";

    /// <summary>Optional query parameter carrying the version (default <c>api-version</c>).</summary>
    public string? QueryParameter { get; set; } = "api-version";

    /// <summary>Version used when the request does not specify one (default <c>1.0</c>).</summary>
    public string DefaultVersion { get; set; } = "1.0";

    /// <summary>Reject requests that do not specify a version (default false: use the default).</summary>
    public bool RequireVersion { get; set; }
}

/// <summary>Supported API versions attached to an endpoint with <c>WithApiVersion(...)</c>.</summary>
public sealed class ElsieApiVersionMetadata
{
    /// <summary>Initializes a new instance of the ElsieApiVersionMetadata class.</summary>
    public ElsieApiVersionMetadata(params string[] versions)
    {
        ArgumentNullException.ThrowIfNull(versions);
        Versions = versions
            .Where(static v => !string.IsNullOrWhiteSpace(v))
            .Select(static v => ElsieApiVersion.Parse(v).ToString())
            .Distinct(StringComparer.Ordinal)
            .ToArray();
    }

    /// <summary>Gets the versions.</summary>
    public IReadOnlyList<string> Versions { get; }
}

/// <summary>Resolves the request API version and rejects unsupported versions with problem+json.</summary>
public sealed class ElsieApiVersioningMiddleware : IElsieMiddleware
{
    internal const string ItemKey = "__elsie_api_version";

    private readonly ElsieApiVersioningOptions _options;

    /// <summary>Initializes a new instance of the ElsieApiVersioningMiddleware class.</summary>
    public ElsieApiVersioningMiddleware(ElsieApiVersioningOptions options)
    {
        _options = options ?? throw new ArgumentNullException(nameof(options));
    }

    /// <summary>Runs the middleware for the request.</summary>
    public async Task InvokeAsync(ElsieContext context, ElsieMiddlewareDelegate next)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(next);

        var metadata = context.Endpoint?.GetMetadata<ElsieApiVersionMetadata>();
        if (metadata is null || metadata.Versions.Count == 0)
        {
            await next(context).ConfigureAwait(false);
            return;
        }

        var requested = context.Request.GetHeader(_options.HeaderName);
        if (string.IsNullOrWhiteSpace(requested) && !string.IsNullOrWhiteSpace(_options.QueryParameter))
        {
            requested = context.Request.GetQuery(_options.QueryParameter!);
        }

        string resolved;
        if (string.IsNullOrWhiteSpace(requested))
        {
            if (_options.RequireVersion)
            {
                context.Result = Unsupported(context, metadata, requested: null);
                return;
            }

            resolved = _options.DefaultVersion;
        }
        else
        {
            resolved = ElsieApiVersion.TryParse(requested, out var parsed) ? parsed.ToString() : requested.Trim();
        }

        if (!metadata.Versions.Contains(resolved, StringComparer.Ordinal))
        {
            context.Result = Unsupported(context, metadata, requested);
            return;
        }

        context.Request.Items[ItemKey] = resolved;
        context.Response.Headers["api-version"] = resolved;
        await next(context).ConfigureAwait(false);
    }

    private static ElsieResult Unsupported(ElsieContext context, ElsieApiVersionMetadata metadata, string? requested)
    {
        var supported = string.Join(", ", metadata.Versions);
        var detail = requested is null
            ? $"An API version is required. Supported versions: {supported}."
            : $"API version '{requested}' is not supported. Supported versions: {supported}.";
        return ElsieResult.Problem(400, "Unsupported API Version", detail)
            .WithHeader("api-supported-versions", supported)
            .WithVary("X-Api-Version");
    }
}

/// <summary>API versioning DI registration, conventions and context access.</summary>
public static class ElsieApiVersioningExtensions
{
    /// <summary>Register the API versioning middleware (header/query resolution, 400 for unsupported versions).</summary>
    public static IServiceCollection AddElsieApiVersioning(
        this IServiceCollection services,
        Action<ElsieApiVersioningOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.AddElsie();
        var options = new ElsieApiVersioningOptions();
        configure?.Invoke(options);
        services.AddSingleton(options);
        services.TryAddSingleton<ElsieApiVersioningMiddleware>();
        services.AddSingleton(new ElsieMiddlewareSetup(p => p.Use<ElsieApiVersioningMiddleware>()));
        return services;
    }

    /// <summary>Declare the API versions this endpoint supports.</summary>
    public static RouteBuilder WithApiVersion(this RouteBuilder builder, params string[] versions)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.Descriptor.AddMetadata(new ElsieApiVersionMetadata(versions));
        return builder;
    }

    /// <summary>Declare the API versions every endpoint on this builder supports.</summary>
    public static TBuilder WithApiVersion<TBuilder>(this TBuilder builder, params string[] versions)
        where TBuilder : IElsieEndpointRouteBuilder
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.Conventions.AddMetadata(new ElsieApiVersionMetadata(versions));
        return builder;
    }

    /// <summary>Declare the API versions every route registered on this module group supports.</summary>
    public static ElsieModuleGroup WithApiVersion(this ElsieModuleGroup group, params string[] versions)
    {
        ArgumentNullException.ThrowIfNull(group);
        group.WithMetadata(new ElsieApiVersionMetadata(versions));
        return group;
    }

    /// <summary>The resolved API version for this request, or null when the endpoint is unversioned.</summary>
    public static string? ApiVersion(this ElsieContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        return context.Request.Items.TryGetValue(ElsieApiVersioningMiddleware.ItemKey, out var value)
            ? value as string
            : null;
    }
}
