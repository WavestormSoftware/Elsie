namespace Elsie.Views;

/// <summary>Host-agnostic view rendering seam.</summary>
public interface IElsieViewEngine
{
    /// <summary>
    /// Render <paramref name="viewName"/> (path under the views root, extension optional)
    /// with <paramref name="model"/> and optional ambient request values.
    /// </summary>
    Task<string> RenderAsync(
        string viewName,
        object? model,
        ElsieViewAmbient? ambient = null,
        CancellationToken cancellationToken = default);
}

/// <summary>Request ambient values exposed to templates as <c>Request</c>.</summary>
public sealed class ElsieViewAmbient
{
    /// <summary>Gets or sets the path.</summary>
    public string Path { get; init; } = "/";
    /// <summary>Gets or sets the query string.</summary>
    public string QueryString { get; init; } = string.Empty;
    /// <summary>Gets or sets the method.</summary>
    public string Method { get; init; } = "GET";
    /// <summary>Gets or sets the scheme.</summary>
    public string? Scheme { get; init; }
    /// <summary>Gets or sets the host.</summary>
    public string? Host { get; init; }
}
