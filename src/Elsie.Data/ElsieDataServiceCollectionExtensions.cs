using System.Data.Common;
using Elsie;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Elsie.Data;

/// <summary>DI registration and request helper for Elsie.Data.</summary>
public static class ElsieDataServiceCollectionExtensions
{
    /// <summary>
    /// Register a singleton connection factory and a scoped <see cref="IElsieDb"/> using the
    /// configured options.
    /// </summary>
    public static IServiceCollection AddElsieData(
        this IServiceCollection services,
        Action<ElsieDataOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configure);
        var options = new ElsieDataOptions();
        configure(options);
        return services.AddElsieData(options);
    }

    /// <summary>Register a singleton connection factory and a scoped <see cref="IElsieDb"/>.</summary>
    public static IServiceCollection AddElsieData(
        this IServiceCollection services,
        ElsieDataOptions options)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(options);
        options.Validate();
        services.AddElsie();
        services.AddSingleton(options);
        services.AddSingleton<IElsieDbConnectionFactory, ElsieDbConnectionFactory>();
        services.AddScoped<ElsieDb>();
        services.AddScoped<IElsieDb>(static provider => provider.GetRequiredService<ElsieDb>());
        return services;
    }

    /// <summary>
    /// Register Elsie.Data with a connection string from <paramref name="configuration"/> (for
    /// example <c>ConnectionStrings:Default</c>) and the given ADO.NET provider factory.
    /// </summary>
    public static IServiceCollection AddElsieData(
        this IServiceCollection services,
        IConfiguration configuration,
        string connectionStringName,
        DbProviderFactory providerFactory,
        Action<ElsieDataOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionStringName);
        ArgumentNullException.ThrowIfNull(providerFactory);
        var connectionString = configuration.GetConnectionString(connectionStringName);
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            throw new InvalidOperationException(
                $"Connection string '{connectionStringName}' was not found in configuration.");
        }

        return services.AddElsieData(options =>
        {
            options.ProviderFactory = providerFactory;
            options.ConnectionString = connectionString;
            configure?.Invoke(options);
        });
    }

    /// <summary>Resolve the scoped database helper for the current request.</summary>
    public static IElsieDb Db(this ElsieContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        return context.GetRequiredService<IElsieDb>();
    }
}
