using System.Data.Common;

namespace Elsie.Data;

/// <summary>
/// Scoped database helper: one lazily opened connection per request/scope, async query helpers
/// over plain ADO.NET, automatic ambient transactions and async migrations support.
/// </summary>
public interface IElsieDb
{
    /// <summary>Active data options.</summary>
    ElsieDataOptions Options { get; }

    /// <summary>The current scoped connection, or null when it has not been opened yet.</summary>
    DbConnection? Connection { get; }

    /// <summary>The active transaction, or null outside a transaction.</summary>
    DbTransaction? CurrentTransaction { get; }

    /// <summary>Open (or return) the scoped connection.</summary>
    ValueTask<DbConnection> OpenConnectionAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Supply an existing connection for this request/scope. The connection is used by all
    /// commands in the scope and is replaced only when no transaction is active.
    /// </summary>
    void UseConnection(DbConnection connection, bool disposeOnScopeEnd = false);

    /// <summary>Execute a statement and return the affected row count.</summary>
    Task<int> ExecuteAsync(string commandText, CancellationToken cancellationToken = default);

    /// <summary>Execute a statement with a parameter object or parameter sequence.</summary>
    Task<int> ExecuteAsync(string commandText, object? parameters, CancellationToken cancellationToken = default);

    /// <summary>Execute a statement with <c>(name, value)</c> params.</summary>
    Task<int> ExecuteAsync(string commandText, params object?[] parameters);

    /// <summary>Execute a statement with <c>(name, value)</c> params and a cancellation token.</summary>
    Task<int> ExecuteAsync(string commandText, CancellationToken cancellationToken, params object?[] parameters);

    /// <summary>Execute a command and return its first column of the first row (default when absent/NULL).</summary>
    Task<T?> ExecuteScalarAsync<T>(string commandText, CancellationToken cancellationToken = default);

    /// <summary>Execute a command with a parameter object or parameter sequence and return a scalar.</summary>
    Task<T?> ExecuteScalarAsync<T>(string commandText, object? parameters, CancellationToken cancellationToken = default);

    /// <summary>Execute a command with <c>(name, value)</c> params and return a scalar.</summary>
    Task<T?> ExecuteScalarAsync<T>(string commandText, params object?[] parameters);

    /// <summary>Execute a command with <c>(name, value)</c> params and a cancellation token.</summary>
    Task<T?> ExecuteScalarAsync<T>(string commandText, CancellationToken cancellationToken, params object?[] parameters);

    /// <summary>Query all rows and map them by column name (or position for tuples/scalars).</summary>
    Task<List<T>> QueryAsync<T>(string commandText, CancellationToken cancellationToken = default);

    /// <summary>Query all rows with a parameter object or parameter sequence.</summary>
    Task<List<T>> QueryAsync<T>(string commandText, object? parameters, CancellationToken cancellationToken = default);

    /// <summary>Query all rows with <c>(name, value)</c> params.</summary>
    Task<List<T>> QueryAsync<T>(string commandText, params object?[] parameters);

    /// <summary>Query all rows with <c>(name, value)</c> params and a cancellation token.</summary>
    Task<List<T>> QueryAsync<T>(string commandText, CancellationToken cancellationToken, params object?[] parameters);

    /// <summary>Return the first row or default/null when the query returns no rows.</summary>
    Task<T?> QueryFirstAsync<T>(string commandText, CancellationToken cancellationToken = default);

    /// <summary>Return the first row with a parameter object or parameter sequence.</summary>
    Task<T?> QueryFirstAsync<T>(string commandText, object? parameters, CancellationToken cancellationToken = default);

    /// <summary>Return the first row with <c>(name, value)</c> params.</summary>
    Task<T?> QueryFirstAsync<T>(string commandText, params object?[] parameters);

    /// <summary>Return the first row with <c>(name, value)</c> params and a cancellation token.</summary>
    Task<T?> QueryFirstAsync<T>(string commandText, CancellationToken cancellationToken, params object?[] parameters);

    /// <summary>Return exactly one row; throws when zero or more than one row is returned.</summary>
    Task<T?> QuerySingleAsync<T>(string commandText, CancellationToken cancellationToken = default);

    /// <summary>Return exactly one row with a parameter object or parameter sequence.</summary>
    Task<T?> QuerySingleAsync<T>(string commandText, object? parameters, CancellationToken cancellationToken = default);

    /// <summary>Return exactly one row with <c>(name, value)</c> params.</summary>
    Task<T?> QuerySingleAsync<T>(string commandText, params object?[] parameters);

    /// <summary>Return exactly one row with <c>(name, value)</c> params and a cancellation token.</summary>
    Task<T?> QuerySingleAsync<T>(string commandText, CancellationToken cancellationToken, params object?[] parameters);

    /// <summary>Return at most one row (null when empty); throws when more than one row is returned.</summary>
    Task<T?> QuerySingleOrDefaultAsync<T>(string commandText, CancellationToken cancellationToken = default);

    /// <summary>Return at most one row with a parameter object or parameter sequence.</summary>
    Task<T?> QuerySingleOrDefaultAsync<T>(string commandText, object? parameters, CancellationToken cancellationToken = default);

    /// <summary>Return at most one row with <c>(name, value)</c> params.</summary>
    Task<T?> QuerySingleOrDefaultAsync<T>(string commandText, params object?[] parameters);

    /// <summary>Return at most one row with <c>(name, value)</c> params and a cancellation token.</summary>
    Task<T?> QuerySingleOrDefaultAsync<T>(string commandText, CancellationToken cancellationToken, params object?[] parameters);

    /// <summary>
    /// Start a transaction scope. Dispose commits on success and rolls back when not committed;
    /// nested calls create a savepoint when the provider supports it.
    /// </summary>
    Task<ElsieDbTransactionScope> BeginTransactionAsync(CancellationToken cancellationToken = default);

    /// <summary>Run an action in a transaction: commit on success, roll back on exception.</summary>
    Task TransactionAsync(Func<CancellationToken, Task> action, CancellationToken cancellationToken = default);

    /// <summary>Run a value-returning action in a transaction: commit on success, roll back on exception.</summary>
    Task<T> TransactionAsync<T>(Func<CancellationToken, Task<T>> action, CancellationToken cancellationToken = default);
}
