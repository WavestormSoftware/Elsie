using System.Data;
using System.Data.Common;
using System.Globalization;

namespace Elsie.Data;

/// <summary>
/// Default scoped <see cref="IElsieDb"/>: lazily opens a connection from the DI factory, keeps
/// one connection per scope, runs commands with configured timeout/mapping options and manages
/// transactions and nested savepoints.
/// </summary>
public sealed class ElsieDb : IElsieDb, IAsyncDisposable, IDisposable
{
    private readonly IElsieDbConnectionFactory? _factory;
    private readonly ElsieDataOptions _options;
    private readonly SemaphoreSlim _connectionGate = new(1, 1);
    private DbConnection? _connection;
    private bool _ownsConnection;
    private ElsieDbTransactionScope? _activeTransaction;
    private int _savepointCounter;
    private bool _disposed;

    /// <summary>Create a scoped database helper over a connection factory.</summary>
    public ElsieDb(IElsieDbConnectionFactory factory, ElsieDataOptions options)
    {
        _factory = factory ?? throw new ArgumentNullException(nameof(factory));
        _options = options ?? throw new ArgumentNullException(nameof(options));
        options.Validate();
    }

    /// <summary>Create a helper around an existing connection (for tests or custom scopes).</summary>
    public ElsieDb(DbConnection connection, ElsieDataOptions? options = null, bool disposeOnScopeEnd = false)
    {
        _connection = connection ?? throw new ArgumentNullException(nameof(connection));
        _options = options ?? new ElsieDataOptions();
        if (_options.CommandTimeout <= TimeSpan.Zero && _options.CommandTimeout != Timeout.InfiniteTimeSpan)
        {
            throw new ArgumentOutOfRangeException(
                nameof(options),
                "CommandTimeout must be positive or Timeout.InfiniteTimeSpan.");
        }

        _ownsConnection = disposeOnScopeEnd;
    }

    /// <inheritdoc />
    public ElsieDataOptions Options => _options;

    /// <inheritdoc />
    public DbConnection? Connection => _connection;

    /// <inheritdoc />
    public DbTransaction? CurrentTransaction => _activeTransaction?.Transaction;

    /// <inheritdoc />
    public async ValueTask<DbConnection> OpenConnectionAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_connection is { State: ConnectionState.Open })
        {
            return _connection;
        }

        await _connectionGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_connection is null)
            {
                var factory = _factory
                    ?? throw new InvalidOperationException("No connection or connection factory is configured.");
                _connection = await factory.OpenAsync(cancellationToken).ConfigureAwait(false);
                _ownsConnection = true;
            }
            else if (_connection.State != ConnectionState.Open)
            {
                await _connection.OpenAsync(cancellationToken).ConfigureAwait(false);
            }

            return _connection;
        }
        finally
        {
            _connectionGate.Release();
        }
    }

    /// <inheritdoc />
    public void UseConnection(DbConnection connection, bool disposeOnScopeEnd = false)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(connection);
        if (_activeTransaction is not null)
        {
            throw new InvalidOperationException("Cannot replace the connection while a transaction is active.");
        }

        if (ReferenceEquals(_connection, connection))
        {
            _ownsConnection = disposeOnScopeEnd;
            return;
        }

        if (_connection is not null && _ownsConnection)
        {
            _connection.Dispose();
        }

        _connection = connection;
        _ownsConnection = disposeOnScopeEnd;
    }

    /// <inheritdoc />
    public Task<int> ExecuteAsync(string commandText, CancellationToken cancellationToken = default) =>
        ExecuteCoreAsync(commandText, null, cancellationToken);

    /// <inheritdoc />
    public Task<int> ExecuteAsync(string commandText, object? parameters, CancellationToken cancellationToken = default) =>
        ExecuteCoreAsync(commandText, parameters, cancellationToken);

    /// <inheritdoc />
    public Task<int> ExecuteAsync(string commandText, params object?[] parameters) =>
        ExecuteCoreAsync(commandText, parameters, CancellationToken.None);

    /// <inheritdoc />
    public Task<int> ExecuteAsync(string commandText, CancellationToken cancellationToken, params object?[] parameters) =>
        ExecuteCoreAsync(commandText, parameters, cancellationToken);

    /// <inheritdoc />
    public Task<T?> ExecuteScalarAsync<T>(string commandText, CancellationToken cancellationToken = default) =>
        ExecuteScalarCoreAsync<T>(commandText, null, cancellationToken);

    /// <inheritdoc />
    public Task<T?> ExecuteScalarAsync<T>(string commandText, object? parameters, CancellationToken cancellationToken = default) =>
        ExecuteScalarCoreAsync<T>(commandText, parameters, cancellationToken);

    /// <inheritdoc />
    public Task<T?> ExecuteScalarAsync<T>(string commandText, params object?[] parameters) =>
        ExecuteScalarCoreAsync<T>(commandText, parameters, CancellationToken.None);

    /// <inheritdoc />
    public Task<T?> ExecuteScalarAsync<T>(string commandText, CancellationToken cancellationToken, params object?[] parameters) =>
        ExecuteScalarCoreAsync<T>(commandText, parameters, cancellationToken);

    /// <inheritdoc />
    public Task<List<T>> QueryAsync<T>(string commandText, CancellationToken cancellationToken = default) =>
        QueryCoreAsync<T>(commandText, null, cancellationToken);

    /// <inheritdoc />
    public Task<List<T>> QueryAsync<T>(string commandText, object? parameters, CancellationToken cancellationToken = default) =>
        QueryCoreAsync<T>(commandText, parameters, cancellationToken);

    /// <inheritdoc />
    public Task<List<T>> QueryAsync<T>(string commandText, params object?[] parameters) =>
        QueryCoreAsync<T>(commandText, parameters, CancellationToken.None);

    /// <inheritdoc />
    public Task<List<T>> QueryAsync<T>(string commandText, CancellationToken cancellationToken, params object?[] parameters) =>
        QueryCoreAsync<T>(commandText, parameters, cancellationToken);

    /// <inheritdoc />
    public Task<T?> QueryFirstAsync<T>(string commandText, CancellationToken cancellationToken = default) =>
        QueryFirstCoreAsync<T>(commandText, null, cancellationToken);

    /// <inheritdoc />
    public Task<T?> QueryFirstAsync<T>(string commandText, object? parameters, CancellationToken cancellationToken = default) =>
        QueryFirstCoreAsync<T>(commandText, parameters, cancellationToken);

    /// <inheritdoc />
    public Task<T?> QueryFirstAsync<T>(string commandText, params object?[] parameters) =>
        QueryFirstCoreAsync<T>(commandText, parameters, CancellationToken.None);

    /// <inheritdoc />
    public Task<T?> QueryFirstAsync<T>(string commandText, CancellationToken cancellationToken, params object?[] parameters) =>
        QueryFirstCoreAsync<T>(commandText, parameters, cancellationToken);

    /// <inheritdoc />
    public Task<T?> QuerySingleAsync<T>(string commandText, CancellationToken cancellationToken = default) =>
        QuerySingleCoreAsync<T>(commandText, null, cancellationToken, orDefault: false);

    /// <inheritdoc />
    public Task<T?> QuerySingleAsync<T>(string commandText, object? parameters, CancellationToken cancellationToken = default) =>
        QuerySingleCoreAsync<T>(commandText, parameters, cancellationToken, orDefault: false);

    /// <inheritdoc />
    public Task<T?> QuerySingleAsync<T>(string commandText, params object?[] parameters) =>
        QuerySingleCoreAsync<T>(commandText, parameters, CancellationToken.None, orDefault: false);

    /// <inheritdoc />
    public Task<T?> QuerySingleAsync<T>(string commandText, CancellationToken cancellationToken, params object?[] parameters) =>
        QuerySingleCoreAsync<T>(commandText, parameters, cancellationToken, orDefault: false);

    /// <inheritdoc />
    public Task<T?> QuerySingleOrDefaultAsync<T>(string commandText, CancellationToken cancellationToken = default) =>
        QuerySingleCoreAsync<T>(commandText, null, cancellationToken, orDefault: true);

    /// <inheritdoc />
    public Task<T?> QuerySingleOrDefaultAsync<T>(string commandText, object? parameters, CancellationToken cancellationToken = default) =>
        QuerySingleCoreAsync<T>(commandText, parameters, cancellationToken, orDefault: true);

    /// <inheritdoc />
    public Task<T?> QuerySingleOrDefaultAsync<T>(string commandText, params object?[] parameters) =>
        QuerySingleCoreAsync<T>(commandText, parameters, CancellationToken.None, orDefault: true);

    /// <inheritdoc />
    public Task<T?> QuerySingleOrDefaultAsync<T>(string commandText, CancellationToken cancellationToken, params object?[] parameters) =>
        QuerySingleCoreAsync<T>(commandText, parameters, cancellationToken, orDefault: true);

    /// <inheritdoc />
    public async Task<ElsieDbTransactionScope> BeginTransactionAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        if (_activeTransaction is not null)
        {
            var savepoint = "elsie_sp_" + Interlocked.Increment(ref _savepointCounter).ToString(CultureInfo.InvariantCulture);
            try
            {
                await _activeTransaction.Transaction.SaveAsync(savepoint, cancellationToken).ConfigureAwait(false);
            }
            catch (NotSupportedException ex)
            {
                throw new ElsieDataException(
                    "The database provider does not support nested transactions (savepoints).",
                    ex);
            }

            return new ElsieDbTransactionScope(this, _activeTransaction.Transaction, savepoint);
        }

        var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        var scope = new ElsieDbTransactionScope(this, transaction, savepoint: null);
        _activeTransaction = scope;
        return scope;
    }

    /// <inheritdoc />
    public async Task TransactionAsync(Func<CancellationToken, Task> action, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(action);
        await using var scope = await BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        await action(cancellationToken).ConfigureAwait(false);
        await scope.CommitAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<T> TransactionAsync<T>(Func<CancellationToken, Task<T>> action, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(action);
        await using var scope = await BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        var result = await action(cancellationToken).ConfigureAwait(false);
        await scope.CommitAsync(cancellationToken).ConfigureAwait(false);
        return result;
    }

    internal void CompleteTransaction(ElsieDbTransactionScope scope)
    {
        if (ReferenceEquals(_activeTransaction, scope))
        {
            _activeTransaction = null;
        }
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        if (_activeTransaction is not null)
        {
            await _activeTransaction.DisposeAsync().ConfigureAwait(false);
            _activeTransaction = null;
        }

        if (_connection is not null && _ownsConnection)
        {
            await _connection.DisposeAsync().ConfigureAwait(false);
        }

        _connection = null;
        _connectionGate.Dispose();
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _activeTransaction?.DisposeSynchronously();
        _activeTransaction = null;
        if (_connection is not null && _ownsConnection)
        {
            _connection.Dispose();
        }

        _connection = null;
        _connectionGate.Dispose();
    }

    private async Task<int> ExecuteCoreAsync(
        string commandText,
        object? parameters,
        CancellationToken cancellationToken)
    {
        var (connection, transaction) = await GetCommandContextAsync(cancellationToken).ConfigureAwait(false);
        return await ElsieDbCommandRunner.ExecuteAsync(
            connection,
            transaction,
            commandText,
            parameters,
            _options,
            timeout: null,
            cancellationToken).ConfigureAwait(false);
    }

    private async Task<T?> ExecuteScalarCoreAsync<T>(
        string commandText,
        object? parameters,
        CancellationToken cancellationToken)
    {
        var (connection, transaction) = await GetCommandContextAsync(cancellationToken).ConfigureAwait(false);
        return await ElsieDbCommandRunner.ExecuteScalarAsync<T>(
            connection,
            transaction,
            commandText,
            parameters,
            _options,
            timeout: null,
            cancellationToken).ConfigureAwait(false);
    }

    private async Task<List<T>> QueryCoreAsync<T>(
        string commandText,
        object? parameters,
        CancellationToken cancellationToken)
    {
        var (connection, transaction) = await GetCommandContextAsync(cancellationToken).ConfigureAwait(false);
        return await ElsieDbCommandRunner.QueryAsync<T>(
            connection,
            transaction,
            commandText,
            parameters,
            _options,
            timeout: null,
            cancellationToken).ConfigureAwait(false);
    }

    private async Task<T?> QueryFirstCoreAsync<T>(
        string commandText,
        object? parameters,
        CancellationToken cancellationToken)
    {
        var (connection, transaction) = await GetCommandContextAsync(cancellationToken).ConfigureAwait(false);
        return await ElsieDbCommandRunner.QueryFirstAsync<T>(
            connection,
            transaction,
            commandText,
            parameters,
            _options,
            timeout: null,
            cancellationToken).ConfigureAwait(false);
    }

    private async Task<T?> QuerySingleCoreAsync<T>(
        string commandText,
        object? parameters,
        CancellationToken cancellationToken,
        bool orDefault)
    {
        var (connection, transaction) = await GetCommandContextAsync(cancellationToken).ConfigureAwait(false);
        return orDefault
            ? await ElsieDbCommandRunner.QuerySingleOrDefaultAsync<T>(
                connection,
                transaction,
                commandText,
                parameters,
                _options,
                timeout: null,
                cancellationToken).ConfigureAwait(false)
            : await ElsieDbCommandRunner.QuerySingleAsync<T>(
                connection,
                transaction,
                commandText,
                parameters,
                _options,
                timeout: null,
                cancellationToken).ConfigureAwait(false);
    }

    private async Task<(DbConnection Connection, DbTransaction? Transaction)> GetCommandContextAsync(
        CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        return (connection, _activeTransaction?.Transaction);
    }
}
