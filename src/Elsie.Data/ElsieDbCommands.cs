using System.Data;
using System.Data.Common;

namespace Elsie.Data;

internal static class ElsieDbCommandRunner
{
    private static readonly ElsieDataOptions DefaultOptions = new();

    public static async Task<int> ExecuteAsync(
        DbConnection connection,
        DbTransaction? transaction,
        string commandText,
        object? parameters,
        ElsieDataOptions options,
        TimeSpan? timeout,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(commandText);
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(options);
        var parsed = ElsieParameterParser.Parse(parameters);
        var openedHere = await OpenIfNeededAsync(connection, cancellationToken).ConfigureAwait(false);
        try
        {
            return await ExecuteCommandAsync(
                connection,
                transaction,
                commandText,
                parsed,
                options,
                timeout,
                cancellationToken,
                static async (command, token) => await command.ExecuteNonQueryAsync(token).ConfigureAwait(false)).ConfigureAwait(false);
        }
        finally
        {
            if (openedHere)
            {
                await connection.CloseAsync().ConfigureAwait(false);
            }
        }
    }

    public static async Task<T?> ExecuteScalarAsync<T>(
        DbConnection connection,
        DbTransaction? transaction,
        string commandText,
        object? parameters,
        ElsieDataOptions options,
        TimeSpan? timeout,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(commandText);
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(options);
        var parsed = ElsieParameterParser.Parse(parameters);
        var openedHere = await OpenIfNeededAsync(connection, cancellationToken).ConfigureAwait(false);
        try
        {
            var value = await ExecuteCommandAsync<object?>(
                connection,
                transaction,
                commandText,
                parsed,
                options,
                timeout,
                cancellationToken,
                static async (command, token) => await command.ExecuteScalarAsync(token).ConfigureAwait(false)).ConfigureAwait(false);
            return (T?)ElsieValueConverter.Convert(value is DBNull ? null : value, typeof(T), "result");
        }
        finally
        {
            if (openedHere)
            {
                await connection.CloseAsync().ConfigureAwait(false);
            }
        }
    }

    public static async Task<List<T>> QueryAsync<T>(
        DbConnection connection,
        DbTransaction? transaction,
        string commandText,
        object? parameters,
        ElsieDataOptions options,
        TimeSpan? timeout,
        CancellationToken cancellationToken) =>
        await RunReaderAsync<T, List<T>>(
            connection,
            transaction,
            commandText,
            parameters,
            options,
            timeout,
            cancellationToken,
            static (reader, plan, token) => ReadAllAsync(reader, plan, token)).ConfigureAwait(false) ?? [];

    public static Task<T?> QueryFirstAsync<T>(
        DbConnection connection,
        DbTransaction? transaction,
        string commandText,
        object? parameters,
        ElsieDataOptions options,
        TimeSpan? timeout,
        CancellationToken cancellationToken) =>
        RunReaderAsync<T, T>(
            connection,
            transaction,
            commandText,
            parameters,
            options,
            timeout,
            cancellationToken,
            static async (reader, plan, token) =>
            {
                if (!await reader.ReadAsync(token).ConfigureAwait(false))
                {
                    return default;
                }

                return plan.Read(reader);
            });

    // RunReaderAsync returns TResult? so QueryFirstAsync can return default when there are no rows.

    public static Task<T?> QuerySingleAsync<T>(
        DbConnection connection,
        DbTransaction? transaction,
        string commandText,
        object? parameters,
        ElsieDataOptions options,
        TimeSpan? timeout,
        CancellationToken cancellationToken) =>
        QuerySingleCoreAsync<T>(
            connection,
            transaction,
            commandText,
            parameters,
            options,
            timeout,
            cancellationToken,
            orDefault: false);

    public static Task<T?> QuerySingleOrDefaultAsync<T>(
        DbConnection connection,
        DbTransaction? transaction,
        string commandText,
        object? parameters,
        ElsieDataOptions options,
        TimeSpan? timeout,
        CancellationToken cancellationToken) =>
        QuerySingleCoreAsync<T>(
            connection,
            transaction,
            commandText,
            parameters,
            options,
            timeout,
            cancellationToken,
            orDefault: true);

    private static async Task<T?> QuerySingleCoreAsync<T>(
        DbConnection connection,
        DbTransaction? transaction,
        string commandText,
        object? parameters,
        ElsieDataOptions options,
        TimeSpan? timeout,
        CancellationToken cancellationToken,
        bool orDefault)
    {
        var rows = await RunReaderAsync<T, List<T>>(
            connection,
            transaction,
            commandText,
            parameters,
            options,
            timeout,
            cancellationToken,
            static async (reader, plan, token) =>
            {
                var items = new List<T>(2);
                while (await reader.ReadAsync(token).ConfigureAwait(false))
                {
                    items.Add(plan.Read(reader));
                    if (items.Count > 1)
                    {
                        break;
                    }
                }

                return items;
            }).ConfigureAwait(false) ?? [];

        if (rows.Count > 1)
        {
            throw new ElsieDataMultipleRowsException(
                $"QuerySingle expected at most one row, but the query returned more than one row.{Environment.NewLine}Command: {commandText}");
        }

        if (rows.Count == 0)
        {
            if (orDefault)
            {
                return default;
            }

            throw new ElsieDataException(
                $"QuerySingle expected exactly one row, but the query returned no rows.{Environment.NewLine}Command: {commandText}");
        }

        return rows[0]!;
    }

    private static async Task<TResult?> RunReaderAsync<TRow, TResult>(
        DbConnection connection,
        DbTransaction? transaction,
        string commandText,
        object? parameters,
        ElsieDataOptions options,
        TimeSpan? timeout,
        CancellationToken cancellationToken,
        Func<DbDataReader, ElsieRowMapper.RowPlan<TRow>, CancellationToken, Task<TResult?>> read)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(commandText);
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(options);
        var parsed = ElsieParameterParser.Parse(parameters);
        var openedHere = await OpenIfNeededAsync(connection, cancellationToken).ConfigureAwait(false);
        try
        {
            return await ExecuteCommandAsync(
                connection,
                transaction,
                commandText,
                parsed,
                options,
                timeout,
                cancellationToken,
                async (command, token) =>
                {
                    await using var reader = await command.ExecuteReaderAsync(token).ConfigureAwait(false);
                    var plan = ElsieRowMapper.GetPlan<TRow>(reader, options);
                    return await read(reader, plan, token).ConfigureAwait(false);
                }).ConfigureAwait(false);
        }
        finally
        {
            if (openedHere)
            {
                await connection.CloseAsync().ConfigureAwait(false);
            }
        }
    }

    private static async Task<T> ExecuteCommandAsync<T>(
        DbConnection connection,
        DbTransaction? transaction,
        string commandText,
        IReadOnlyList<KeyValuePair<string, object?>> parameters,
        ElsieDataOptions options,
        TimeSpan? timeout,
        CancellationToken cancellationToken,
        Func<DbCommand, CancellationToken, Task<T>> action)
    {
        var effectiveTimeout = timeout ?? options.CommandTimeout;
        if (effectiveTimeout <= TimeSpan.Zero && effectiveTimeout != Timeout.InfiniteTimeSpan)
        {
            throw new ArgumentOutOfRangeException(
                nameof(timeout),
                "Statement timeout must be positive or Timeout.InfiniteTimeSpan.");
        }

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        if (effectiveTimeout != Timeout.InfiniteTimeSpan)
        {
            timeoutCts.CancelAfter(effectiveTimeout);
        }

        var token = timeoutCts.Token;
        using var command = connection.CreateCommand();
        command.CommandText = commandText;
        command.CommandType = CommandType.Text;
        command.Transaction = transaction;
        command.CommandTimeout = effectiveTimeout == Timeout.InfiniteTimeSpan
            ? 0
            : (int)Math.Clamp(Math.Ceiling(effectiveTimeout.TotalSeconds), 1, int.MaxValue);

        foreach (var (name, value) in parameters)
        {
            var parameter = command.CreateParameter();
            parameter.ParameterName = "@" + name;
            parameter.Value = value ?? DBNull.Value;
            command.Parameters.Add(parameter);
        }

        try
        {
            return await action(command, token).ConfigureAwait(false);
        }
        catch (ElsieDataException)
        {
            throw;
        }
        catch (OperationCanceledException ex) when (!cancellationToken.IsCancellationRequested)
        {
            var reportedTimeout = effectiveTimeout == Timeout.InfiniteTimeSpan ? (TimeSpan?)null : effectiveTimeout;
            throw ElsieDbCommandException.Create(
                commandText,
                parameters,
                reportedTimeout,
                options.HideParameterValues,
                isTimeout: true,
                $"operation was cancelled by the statement timeout ({ex.Message})",
                ex);
        }
        catch (DbException ex)
        {
            var reportedTimeout = effectiveTimeout == Timeout.InfiniteTimeSpan ? (TimeSpan?)null : effectiveTimeout;
            throw ElsieDbCommandException.Create(
                commandText,
                parameters,
                reportedTimeout,
                options.HideParameterValues,
                isTimeout: false,
                ex.Message,
                ex);
        }
    }

    private static async Task<bool> OpenIfNeededAsync(DbConnection connection, CancellationToken cancellationToken)
    {
        if (connection.State == ConnectionState.Open)
        {
            return false;
        }

        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        return true;
    }

    private static async Task<List<T>?> ReadAllAsync<T>(
        DbDataReader reader,
        ElsieRowMapper.RowPlan<T> plan,
        CancellationToken cancellationToken)
    {
        var rows = new List<T>();
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            rows.Add(plan.Read(reader));
        }

        return rows;
    }
}
