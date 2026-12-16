using System.Reflection;
using System.Text.Json;

namespace Elsie;

/// <summary>
/// Handles uncaught exceptions from Elsie pipelines/handlers. Return a result to write; throw to rethrow.
/// </summary>
public delegate Task<ElsieResult> ElsieExceptionHandler(
    ElsieContext context,
    Exception exception,
    CancellationToken cancellationToken);

/// <summary>
/// Predicate for a custom route constraint. Receives the raw path segment value.
/// </summary>
public delegate bool ElsieRouteConstraint(string value);

/// <summary>
/// Configuration for Elsie module discovery and runtime behavior.
/// </summary>
public sealed class ElsieOptions
{
    /// <summary>
    /// Assemblies scanned for <see cref="ElsieModule"/> subclasses when AddElsie enables scanning.
    /// </summary>
    public IList<Assembly> AssembliesToScan { get; } = new List<Assembly>();

    /// <summary>
    /// When true (default), the entry assembly is included in module scanning.
    /// </summary>
    public bool ScanEntryAssembly { get; set; } = true;

    /// <summary>
    /// JSON serializer options used by <see cref="ElsieContext.BindJsonAsync{T}"/>,
    /// <see cref="ElsieContext.Json{T}"/>, and binding helpers when no explicit options are passed.
    /// Static <see cref="ElsieResult.Json{T}"/> uses <see cref="ElsieJson.DefaultOptions"/> (framework defaults).
    /// </summary>
    public JsonSerializerOptions JsonSerializerOptions { get; set; } = new(JsonSerializerDefaults.Web);

    /// <summary>
    /// When true, the default exception handler can return the Development diagnostics page with
    /// exception type/message/stack (escaped). Keep false in production. Elsie host integration
    /// enables this automatically in Development, and ensures Production never renders details.
    /// </summary>
    public bool ShowExceptionDetails { get; set; }

    /// <summary>
    /// Development-only diagnostics page settings. The page is never rendered in Production.
    /// Disable it with <c>AddElsieDevErrorPage(o =&gt; o.Enabled = false)</c> or
    /// <c>app.DevErrorPage(o =&gt; o.Enabled = false)</c>.
    /// </summary>
    public ElsieDevErrorPageOptions DevErrorPage { get; } = new();

    /// <summary>
    /// Effective environment name set by the host (for example Development or Production).
    /// When null (Core-only usage), explicit <see cref="ShowExceptionDetails"/> remains an opt-in.
    /// </summary>
    public string? EnvironmentName { get; set; }

    internal bool IsDevErrorPageEnabled =>
        ShowExceptionDetails
        && DevErrorPage.Enabled
        && (EnvironmentName is null
            || string.Equals(EnvironmentName, "Development", StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Handler for uncaught exceptions thrown by middleware or route handlers.
    /// Applied by the terminal <see cref="Middleware.ElsieExceptionHandlerMiddleware"/> after
    /// <see cref="ElsieRequestException"/> mapping. Defaults to a safe 500 problem without
    /// exception detail. Set to <c>null</c> to rethrow to the host pipeline.
    /// </summary>
    public ElsieExceptionHandler? ExceptionHandler { get; set; }

    /// <summary>Creates options with the built-in default exception handler.</summary>
    public ElsieOptions()
    {
        ExceptionHandler = DefaultExceptionHandler;
    }

    private Task<ElsieResult> DefaultExceptionHandler(ElsieContext ctx, Exception ex, CancellationToken ct)
    {
        if (!IsDevErrorPageEnabled)
        {
            return Task.FromResult(ctx.Problem(500, "Internal Server Error"));
        }

        var context = Diagnostics.ElsieDevErrorContext.FromContext(ctx, ex);
        return Task.FromResult(Diagnostics.ElsieDevErrorPageRenderer.ToResult(context, 500, DevErrorPage));
    }

    /// <summary>
    /// When true (default), a HEAD request that has no explicit HEAD route falls back to a matching GET handler.
    /// </summary>
    public bool ImplicitHead { get; set; } = true;

    /// <summary>
    /// When true (default), endpoint results are checked against the request <c>Accept</c> header
    /// and negotiated responses add <c>Vary: Accept</c>. Set false when the app handles content
    /// negotiation itself and wants no automatic <c>Vary: Accept</c> or 406 response.
    /// </summary>
    public bool AutomaticContentNegotiation { get; set; } = true;

    /// <summary>
    /// Max request body size accepted by <see cref="ElsieContext.BindJsonAsync{T}"/> / form binding (default 4 MB).
    /// </summary>
    public long MaxBindBodySize { get; set; } = 4 * 1024 * 1024;

    /// <summary>Max size of a single multipart file part (default 20 MB).</summary>
    public long MaxFormFileBytes { get; set; } = 20 * 1024 * 1024;

    /// <summary>Max number of multipart file parts accepted (default 20).</summary>
    public int MaxFormFiles { get; set; } = 20;

    /// <summary>
    /// Multipart file parts at or below this size stay in memory; larger parts spill to a temp file
    /// (deleted when the <see cref="ElsieFormFile"/> / form collection is disposed). Default 1 MiB.
    /// </summary>
    public long MultipartMemoryThresholdBytes { get; set; } = 1L * 1024 * 1024;

    /// <summary>
    /// Custom route constraints keyed by name (case-insensitive). Built-ins cannot be overwritten.
    /// Example: <c>options.RouteConstraints["slug"] = v =&gt; v.All(char.IsLetterOrDigit);</c>
    /// </summary>
    public IDictionary<string, ElsieRouteConstraint> RouteConstraints { get; } =
        new Dictionary<string, ElsieRouteConstraint>(StringComparer.OrdinalIgnoreCase);

}
