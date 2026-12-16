using System.Data.Common;

namespace Elsie.Data;

/// <summary>
/// Async ADO.NET helpers directly on a <see cref="DbConnection"/>. Use <see cref="IElsieDb"/>
/// (registered by <c>AddElsieData</c>) for DI-configured options, scoped connections and
/// transactions. These extensions use default options.
/// </summary>
public static class ElsieDbConnectionExtensions
{
    private static readonly ElsieDataOptions DefaultOptions = new();

    public static Task<int> ExecuteAsync(
        this DbConnection connection,
        string commandText,
        object? parameters = null,
        DbTransaction? transaction = null,
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default) =>
        ElsieDbCommandRunner.ExecuteAsync(
            connection,
            transaction,
            commandText,
            parameters,
            DefaultOptions,
            timeout,
            cancellationToken);

    public static Task<T?> ExecuteScalarAsync<T>(
        this DbConnection connection,
        string commandText,
        object? parameters = null,
        DbTransaction? transaction = null,
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default) =>
        ElsieDbCommandRunner.ExecuteScalarAsync<T>(
            connection,
            transaction,
            commandText,
            parameters,
            DefaultOptions,
            timeout,
            cancellationToken);

    public static Task<List<T>> QueryAsync<T>(
        this DbConnection connection,
        string commandText,
        object? parameters = null,
        DbTransaction? transaction = null,
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default) =>
        ElsieDbCommandRunner.QueryAsync<T>(
            connection,
            transaction,
            commandText,
            parameters,
            DefaultOptions,
            timeout,
            cancellationToken);

    public static Task<T?> QueryFirstAsync<T>(
        this DbConnection connection,
        string commandText,
        object? parameters = null,
        DbTransaction? transaction = null,
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default) =>
        ElsieDbCommandRunner.QueryFirstAsync<T>(
            connection,
            transaction,
            commandText,
            parameters,
            DefaultOptions,
            timeout,
            cancellationToken);

    public static Task<T?> QuerySingleAsync<T>(
        this DbConnection connection,
        string commandText,
        object? parameters = null,
        DbTransaction? transaction = null,
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default) =>
        ElsieDbCommandRunner.QuerySingleAsync<T>(
            connection,
            transaction,
            commandText,
            parameters,
            DefaultOptions,
            timeout,
            cancellationToken);

    public static Task<T?> QuerySingleOrDefaultAsync<T>(
        this DbConnection connection,
        string commandText,
        object? parameters = null,
        DbTransaction? transaction = null,
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default) =>
        ElsieDbCommandRunner.QuerySingleOrDefaultAsync<T>(
            connection,
            transaction,
            commandText,
            parameters,
            DefaultOptions,
            timeout,
            cancellationToken);
}
