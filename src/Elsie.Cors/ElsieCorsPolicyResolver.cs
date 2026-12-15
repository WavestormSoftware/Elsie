using Elsie.Endpoints;
using Elsie.Routing;

namespace Elsie.Cors;

/// <summary>Resolves the CORS policy for a route: endpoint metadata, then route item, then default.</summary>
internal static class ElsieCorsPolicyResolver
{
    public static ElsieCorsPolicy Resolve(ElsieCorsOptions options, RouteDescriptor? route)
    {
        ArgumentNullException.ThrowIfNull(options);
        string? name = null;
        if (route is not null)
        {
            if (route.GetMetadata<ElsieCorsMetadata>() is { } metadata)
            {
                name = metadata.PolicyName;
            }
            else if (route.TryGetCorsPolicyName(out var itemName) && itemName is not null)
            {
                name = itemName;
            }
        }

        if (name is not null && options.TryGetPolicy(name, out var named))
        {
            return named;
        }

        return options.GetRequiredPolicy(options.DefaultPolicy);
    }
}

/// <summary>Header helpers that keep existing <c>Vary</c> values intact.</summary>
internal static class ElsieCorsHeaders
{
    public static ElsieResult Apply(ElsieResult result, IReadOnlyList<KeyValuePair<string, string>> headers)
    {
        foreach (var (name, value) in headers)
        {
            if (name.Equals("Vary", StringComparison.OrdinalIgnoreCase))
            {
                result = WithVary(result, value);
            }
            else
            {
                result = result.WithHeader(name, value);
            }
        }

        return result;
    }

    public static ElsieResult WithVary(ElsieResult result, params string[] tokens)
    {
        foreach (var raw in tokens)
        {
            foreach (var token in raw.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
            {
                if (!HasVaryToken(result, token))
                {
                    result = result.WithAddedHeader("Vary", token);
                }
            }
        }

        return result;
    }

    private static bool HasVaryToken(ElsieResult result, string token)
    {
        if (!result.Headers.TryGetValues("Vary", out var values))
        {
            return false;
        }

        foreach (var value in values)
        {
            foreach (var part in value.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
            {
                if (part.Equals(token, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
        }

        return false;
    }
}
