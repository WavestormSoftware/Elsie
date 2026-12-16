using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Elsie.Data.Sqlite;

/// <summary>SQLite wiring for <see cref="ElsieDataOptions"/> and DI.</summary>
public static class ElsieSqliteDataExtensions
{
    /// <summary>Use Microsoft.Data.Sqlite with the given connection string.</summary>
    public static ElsieDataOptions UseSqlite(this ElsieDataOptions options, string connectionString)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
        options.ProviderFactory = SqliteFactory.Instance;
        options.ConnectionString = connectionString;
        return options;
    }

    /// <summary>Register Elsie.Data with SQLite and the given connection string.</summary>
    public static IServiceCollection AddElsieDataSqlite(
        this IServiceCollection services,
        string connectionString,
        Action<ElsieDataOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
        return services.AddElsieData(options =>
        {
            options.UseSqlite(connectionString);
            configure?.Invoke(options);
        });
    }

    /// <summary>
    /// Register Elsie.Data with SQLite and a connection string from configuration
    /// (for example <c>ConnectionStrings:Default</c>).
    /// </summary>
    public static IServiceCollection AddElsieDataSqlite(
        this IServiceCollection services,
        IConfiguration configuration,
        string connectionStringName = "Default",
        Action<ElsieDataOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        return services.AddElsieData(
            configuration,
            connectionStringName,
            SqliteFactory.Instance,
            configure);
    }
}
