namespace Elsie.Routing;

/// <summary>Represents route match.</summary>
public sealed class RouteMatch
{
    /// <summary>Initializes a new instance of the RouteMatch class.</summary>
    public RouteMatch(RouteDescriptor route, IReadOnlyDictionary<string, string> routeValues)
    {
        Route = route ?? throw new ArgumentNullException(nameof(route));
        RouteValues = routeValues ?? throw new ArgumentNullException(nameof(routeValues));
    }

    /// <summary>Gets the route.</summary>
    public RouteDescriptor Route { get; }
    /// <summary>Gets the route values.</summary>
    public IReadOnlyDictionary<string, string> RouteValues { get; }
}
