using System.Data.Common;

namespace Elsie.Data;

/// <summary>Creates and opens provider connections from <see cref="ElsieDataOptions"/>.</summary>
public interface IElsieDbConnectionFactory
{
    /// <summary>Create a closed connection.</summary>
    DbConnection Create();

    /// <summary>Create and open a connection.</summary>
    ValueTask<DbConnection> OpenAsync(CancellationToken cancellationToken = default);
}

/// <summary>Default connection factory over a <see cref="DbProviderFactory"/> or custom delegate.</summary>
public sealed class ElsieDbConnectionFactory : IElsieDbConnectionFactory
{
    private readonly ElsieDataOptions _options;

    /// <summary>Initializes a new instance of the ElsieDbConnectionFactory class.</summary>
    public ElsieDbConnectionFactory(ElsieDataOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        options.Validate();
        _options = options;
    }

    /// <summary>Creates .</summary>
    public DbConnection Create()
    {
        if (_options.ConnectionFactory is not null)
        {
            return _options.ConnectionFactory()
                ?? throw new InvalidOperationException("The Elsie.Data ConnectionFactory returned null.");
        }

        var providerFactory = _options.ProviderFactory
            ?? throw new InvalidOperationException("Elsie.Data has no ProviderFactory configured.");
        var connection = providerFactory.CreateConnection()
            ?? throw new InvalidOperationException(
                $"ProviderFactory '{providerFactory.GetType().FullName}' did not create a connection.");
        connection.ConnectionString = _options.ConnectionString;
        return connection;
    }

    /// <summary>Opens async.</summary>
    public async ValueTask<DbConnection> OpenAsync(CancellationToken cancellationToken = default)
    {
        var connection = Create();
        try
        {
            await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
            return connection;
        }
        catch
        {
            await connection.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }
}
