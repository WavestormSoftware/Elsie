namespace Elsie.Routing;

/// <summary>
/// Wire protocol used by <c>elsie routes</c> to read the route table from an app process.
/// </summary>
internal static class ElsieRouteListingProtocol
{
    /// <summary>Environment variable that asks an Elsie app to print its routes and exit.</summary>
    public const string EnvironmentVariable = "ELSIE_CLI_ROUTES";

    /// <summary>Command-line switch that asks an Elsie app to print its routes and exit.</summary>
    public const string Argument = "--elsie-routes";

    /// <summary>Line written before the route JSON payload.</summary>
    public const string BeginMarker = "__ELSIE_ROUTES_BEGIN__";

    /// <summary>Line written after the route JSON payload.</summary>
    public const string EndMarker = "__ELSIE_ROUTES_END__";
}
