namespace Elsie.Routing;

/// <summary>Values for route lookup status.</summary>
public enum RouteLookupStatus
{
    /// <summary>The not found value.</summary>
    NotFound = 0,
    /// <summary>The method not allowed value.</summary>
    MethodNotAllowed = 1,
    /// <summary>The matched value.</summary>
    Matched = 2,
    /// <summary>The not implemented value.</summary>
    NotImplemented = 3
}

/// <summary>
/// Result of matching a method + path against the route table.
/// </summary>
public sealed class RouteLookup
{
    private static readonly IReadOnlyList<string> NoMethods = Array.Empty<string>();

    private RouteLookup(RouteLookupStatus status, RouteMatch? match, IReadOnlyList<string> allowedMethods)
    {
        Status = status;
        Match = match;
        AllowedMethods = allowedMethods;
    }

    /// <summary>Gets the status.</summary>
    public RouteLookupStatus Status { get; }
    /// <summary>Gets the match.</summary>
    public RouteMatch? Match { get; }
    /// <summary>Gets the allowed methods.</summary>
    public IReadOnlyList<string> AllowedMethods { get; }

    /// <summary>Not found.</summary>
    public static RouteLookup NotFound() => new(RouteLookupStatus.NotFound, match: null, NoMethods);

    /// <summary>Method not allowed.</summary>
    public static RouteLookup MethodNotAllowed(IReadOnlyList<string> allowedMethods) =>
        new(RouteLookupStatus.MethodNotAllowed, match: null, allowedMethods);

    /// <summary>The request method is not implemented by this route table (RFC 9110 §15.6.2 → 501).</summary>
    public static RouteLookup NotImplemented() => new(RouteLookupStatus.NotImplemented, match: null, NoMethods);

    /// <summary>Matched.</summary>
    public static RouteLookup Matched(RouteMatch match) =>
        new(RouteLookupStatus.Matched, match, NoMethods);
}
