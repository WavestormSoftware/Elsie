using System.Data.Common;

namespace Elsie.Data;

/// <summary>
/// Configuration for Elsie.Data: how to create connections, the default statement timeout,
/// optional column-prefix stripping for row mapping and parameter-value redaction in errors.
/// </summary>
public sealed class ElsieDataOptions
{
    /// <summary>
    /// Provider ADO.NET connection string. Used when <see cref="ProviderFactory"/> is set and
    /// <see cref="ConnectionFactory"/> is null.
    /// </summary>
    public string? ConnectionString { get; set; }

    /// <summary>
    /// Provider factory (for example <c>NpgsqlFactory.Instance</c>,
    /// <c>SqlClientFactory.Instance</c>, <c>MySqlConnectorFactory.Instance</c> or the SQLite
    /// package's SQLite factory).
    /// </summary>
    public DbProviderFactory? ProviderFactory { get; set; }

    /// <summary>
    /// Optional custom connection factory. Takes precedence over <see cref="ProviderFactory"/>
    /// and <see cref="ConnectionString"/>.
    /// </summary>
    public Func<DbConnection>? ConnectionFactory { get; set; }

    /// <summary>Default command timeout. Use <see cref="Timeout.InfiniteTimeSpan"/> to disable.</summary>
    public TimeSpan CommandTimeout { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>
    /// Optional column prefix removed before matching column names to members. Matching always
    /// ignores case. For example <c>ColumnPrefix = "p_"</c> maps column <c>p_name</c> to <c>Name</c>.
    /// </summary>
    public string? ColumnPrefix { get; set; }

    /// <summary>
    /// When true, parameter values are replaced with <c>***</c> in
    /// <see cref="ElsieDbCommandException"/> messages and its <see cref="ElsieDbCommandException.Parameters"/>.
    /// </summary>
    public bool HideParameterValues { get; set; }

    internal void Validate()
    {
        if (CommandTimeout <= TimeSpan.Zero && CommandTimeout != Timeout.InfiniteTimeSpan)
        {
            throw new ArgumentOutOfRangeException(
                nameof(CommandTimeout),
                "CommandTimeout must be positive or Timeout.InfiniteTimeSpan.");
        }

        if (ConnectionFactory is null && ProviderFactory is null)
        {
            throw new InvalidOperationException(
                "Elsie.Data needs ProviderFactory (with ConnectionString) or ConnectionFactory.");
        }

        if (ConnectionFactory is null && string.IsNullOrWhiteSpace(ConnectionString))
        {
            throw new InvalidOperationException("Elsie.Data needs a non-empty ConnectionString.");
        }
    }
}
