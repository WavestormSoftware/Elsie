using System.Data.Common;

namespace Elsie.Data;

/// <summary>
/// Transaction scope returned by <see cref="IElsieDb.BeginTransactionAsync"/>. Call
/// <see cref="CommitAsync"/> on success; disposing an uncommitted scope rolls back. For nested
/// scopes, commit releases the savepoint and rollback rolls back to it.
/// </summary>
public sealed class ElsieDbTransactionScope : IAsyncDisposable
{
    private readonly ElsieDb _owner;
    private readonly DbTransaction _transaction;
    private readonly string? _savepoint;
    private bool _completed;
    private bool _disposed;

    internal ElsieDbTransactionScope(
        ElsieDb owner,
        DbTransaction transaction,
        string? savepoint)
    {
        _owner = owner;
        _transaction = transaction;
        _savepoint = savepoint;
    }

    /// <summary>True when this scope is a savepoint inside an outer transaction.</summary>
    public bool IsSavepoint => _savepoint is not null;

    /// <summary>True after an explicit commit or rollback.</summary>
    public bool IsCompleted => _completed;

    internal DbTransaction Transaction => _transaction;

    /// <summary>Commit the outer transaction or release this nested savepoint.</summary>
    public async Task CommitAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_completed)
        {
            throw new InvalidOperationException("The transaction scope is already completed.");
        }

        if (_savepoint is null)
        {
            await _transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        }
        else
        {
            try
            {
                await _transaction.ReleaseAsync(_savepoint, cancellationToken).ConfigureAwait(false);
            }
            catch (NotSupportedException)
            {
                // Some providers support SAVEPOINT/ROLLBACK TO but not RELEASE; leaving the
                // savepoint until the outer transaction ends has the same committed effect.
            }
        }

        _completed = true;
        _owner.CompleteTransaction(this);
    }

    /// <summary>Roll back the outer transaction or roll back to this nested savepoint.</summary>
    public async Task RollbackAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_completed)
        {
            throw new InvalidOperationException("The transaction scope is already completed.");
        }

        if (_savepoint is null)
        {
            await _transaction.RollbackAsync(cancellationToken).ConfigureAwait(false);
        }
        else
        {
            await _transaction.RollbackAsync(_savepoint, cancellationToken).ConfigureAwait(false);
        }

        _completed = true;
        _owner.CompleteTransaction(this);
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        if (!_completed)
        {
            try
            {
                if (_savepoint is null)
                {
                    await _transaction.RollbackAsync(CancellationToken.None).ConfigureAwait(false);
                }
                else
                {
                    await _transaction.RollbackAsync(_savepoint, CancellationToken.None).ConfigureAwait(false);
                }
            }
            catch (Exception ex) when (ex is DbException or InvalidOperationException or NotSupportedException or ObjectDisposedException)
            {
                // Disposal must not hide the original exception; the provider will discard the
                // transaction when the connection is disposed or returned to the pool.
            }

            _completed = true;
        }

        if (_savepoint is null)
        {
            await _transaction.DisposeAsync().ConfigureAwait(false);
        }

        _owner.CompleteTransaction(this);
    }

    internal void DisposeSynchronously()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        if (!_completed)
        {
            try
            {
                if (_savepoint is null)
                {
                    _transaction.Rollback();
                }
                else
                {
                    _transaction.Rollback(_savepoint);
                }
            }
            catch (Exception ex) when (ex is DbException or InvalidOperationException or NotSupportedException or ObjectDisposedException)
            {
            }

            _completed = true;
        }

        if (_savepoint is null)
        {
            _transaction.Dispose();
        }

        _owner.CompleteTransaction(this);
    }
}
