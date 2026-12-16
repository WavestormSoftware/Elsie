namespace Elsie;

/// <summary>
/// Controls the developer diagnostics page rendered for unhandled exceptions in Development.
/// Production always returns the generic RFC 9457 500 problem response, regardless of these options.
/// </summary>
public sealed class ElsieDevErrorPageOptions
{
    /// <summary>
    /// When true (default), Development renders the rich HTML diagnostics page. Set false to
    /// return the plain RFC 9457 Problem Details response instead.
    /// </summary>
    public bool Enabled { get; set; } = true;

    /// <summary>Number of source lines to show before the failing line (default 4).</summary>
    public int SourceLinesBefore { get; set; } = 4;

    /// <summary>Number of source lines to show after the failing line (default 4).</summary>
    public int SourceLinesAfter { get; set; } = 4;
}
