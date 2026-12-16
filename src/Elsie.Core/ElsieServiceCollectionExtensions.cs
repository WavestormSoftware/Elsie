using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using Elsie.Middleware;
using Elsie.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Elsie;

/// <summary>Represents service collection extensions.</summary>
public static class ElsieServiceCollectionExtensions
{
    /// <summary>
    /// Registers core Elsie services (modules, routes, dispatcher). Host packages add transport adapters.
    /// Repeat calls compose <paramref name="configure"/> onto the single registered <see cref="ElsieOptions"/> instance.
    /// </summary>
    public static IServiceCollection AddElsie(this IServiceCollection services, Action<ElsieOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(services);

        var options = GetOrCreateOptionsInstance(services);
        if (configure is not null)
        {
            configure(options);
        }

        services.TryAddSingleton<Middleware.ElsieExceptionHandlerMiddleware>();
        services.TryAddSingleton<Middleware.ElsieMiddlewarePipeline>(sp =>
        {
            var pipeline = new Middleware.ElsieMiddlewarePipeline();
            var setups = sp.GetServices<ElsieMiddlewareSetup>().ToArray();
            // Outer setups run before the exception handler so they see its error results
            // (for example CORS headers on 404/405/500 responses).
            foreach (var setup in setups.Where(static s => s.Outer))
            {
                setup.Configure(pipeline);
            }

            // Terminal exception handler wraps every other middleware.
            pipeline.Use(sp.GetRequiredService<Middleware.ElsieExceptionHandlerMiddleware>());
            foreach (var setup in setups.Where(static s => !s.Outer))
            {
                setup.Configure(pipeline);
            }

            return pipeline;
        });
        services.TryAddSingleton<RouteTable>(sp =>
        {
            var modules = sp.GetServices<ElsieModule>().ToArray();
            var endpoints = sp.GetServices<Endpoints.ElsieEndpointRegistry>().SelectMany(r => r.Routes);
            var opts = sp.GetRequiredService<ElsieOptions>();
            return new RouteTable(
                modules.SelectMany(m => m.Routes).Concat(endpoints),
                opts);
        });
        services.TryAddSingleton<ElsieDispatcher>();

        RegisterScannedModules(services, options);

        return services;
    }

    /// <summary>
    /// Adds or configures Development-only error page options. Use
    /// <c>AddElsieDevErrorPage(o =&gt; o.Enabled = false)</c> to render plain RFC 9457 Problem
    /// Details for Development exceptions instead of the rich diagnostics page.
    /// </summary>
    public static IServiceCollection AddElsieDevErrorPage(
        this IServiceCollection services,
        Action<ElsieDevErrorPageOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.AddElsie(o => configure?.Invoke(o.DevErrorPage));
        return services;
    }

    /// <summary>
    /// Configures application-wide middleware (ordering: FIFO pre / LIFO post).
    /// Multiple calls compose in registration order onto the single application pipeline.
    /// This is the middleware replacement for the removed <c>ConfigureElsiePipelines</c> hooks API.
    /// </summary>
    public static IServiceCollection AddElsieMiddleware(
        this IServiceCollection services,
        Action<Middleware.ElsieMiddlewarePipeline> configure)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configure);

        services.AddElsie();
        services.AddSingleton(new ElsieMiddlewareSetup(configure));
        return services;
    }

    /// <summary>Adds elsie module&lt;t module&gt;.</summary>
    public static IServiceCollection AddElsieModule<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TModule>(
        this IServiceCollection services)
        where TModule : ElsieModule
    {
        ArgumentNullException.ThrowIfNull(services);
        services.TryAddEnumerable(ServiceDescriptor.Singleton<ElsieModule, TModule>());
        services.TryAddSingleton<TModule>();
        return services;
    }

    /// <summary>
    /// Returns the single registered <see cref="ElsieOptions"/> ImplementationInstance.
    /// Registers a fresh instance when missing. Never returns a detached options object.
    /// </summary>
    private static ElsieOptions GetOrCreateOptionsInstance(IServiceCollection services)
    {
        foreach (var descriptor in services)
        {
            if (descriptor.ServiceType != typeof(ElsieOptions))
            {
                continue;
            }

            if (descriptor.ImplementationInstance is ElsieOptions existing)
            {
                return existing;
            }

            throw new InvalidOperationException(
                "ElsieOptions is registered without an ImplementationInstance. " +
                "Call AddElsie() before custom ElsieOptions registrations, or register " +
                "ServiceDescriptor.Singleton(new ElsieOptions()).");
        }

        var options = new ElsieOptions();
        services.AddSingleton(options);
        return options;
    }

    /// <summary>
    /// Scans assemblies for <see cref="ElsieModule"/> subclasses. Assembly scanning is inherently
    /// incompatible with trimming/AOT; AOT apps should set <see cref="ElsieOptions.ScanEntryAssembly"/>
    /// to false and register modules explicitly. The suppression is scoped to this opt-in path.
    /// </summary>
    [UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "Assembly scanning is opt-in; AOT apps register modules explicitly.")]
    [UnconditionalSuppressMessage("Trimming", "IL2072", Justification = "Assembly scanning is opt-in; AOT apps register modules explicitly.")]
    private static void RegisterScannedModules(IServiceCollection services, ElsieOptions options)
    {
        var assemblies = new List<Assembly>(options.AssembliesToScan);
        if (options.ScanEntryAssembly)
        {
            var entry = Assembly.GetEntryAssembly();
            if (entry is not null && assemblies.All(a => a != entry))
            {
                assemblies.Add(entry);
            }
        }

        foreach (var assembly in assemblies)
        {
            IEnumerable<Type> types;
            try
            {
                types = assembly.GetTypes();
            }
            catch (ReflectionTypeLoadException ex)
            {
                types = ex.Types.Where(t => t is not null)!;
            }

            foreach (var type in types)
            {
                if (type is null || type.IsAbstract || !typeof(ElsieModule).IsAssignableFrom(type))
                {
                    continue;
                }

                services.TryAddEnumerable(ServiceDescriptor.Singleton(typeof(ElsieModule), type));
                services.TryAddSingleton(type);
            }
        }
    }
}

/// <summary>
/// Registration hook so middleware configures compose onto the single application pipeline.
/// Extension packages (Cors, Auth, HealthChecks, ...) add one setup per <c>AddXxx</c> call.
/// </summary>
public sealed class ElsieMiddlewareSetup
{
    /// <summary>Initializes a new instance of the ElsieMiddlewareSetup class.</summary>
    public ElsieMiddlewareSetup(Action<Middleware.ElsieMiddlewarePipeline> configure)
    {
        Configure = configure ?? throw new ArgumentNullException(nameof(configure));
    }

    /// <summary>Gets the configure.</summary>
    public Action<Middleware.ElsieMiddlewarePipeline> Configure { get; }

    /// <summary>
    /// When true the middleware is placed outside the exception handler, so it also post-processes
    /// error results produced by it (CORS headers on error responses).
    /// </summary>
    public bool Outer { get; init; }
}
