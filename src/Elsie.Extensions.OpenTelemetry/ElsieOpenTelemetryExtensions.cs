using Elsie.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using OpenTelemetry;
using OpenTelemetry.Metrics;
using OpenTelemetry.Trace;

namespace Elsie.OpenTelemetry;

/// <summary>Configuration for <c>AddElsieOpenTelemetry</c>.</summary>
public sealed class ElsieOpenTelemetryOptions
{
    /// <summary>Enable tracing for <c>ActivitySource("Elsie")</c>. Default true.</summary>
    public bool EnableTracing { get; set; } = true;

    /// <summary>Enable metrics for <c>Meter("Elsie")</c>. Default true.</summary>
    public bool EnableMetrics { get; set; } = true;

    /// <summary>
    /// Customize the tracer provider builder (add processors/exporters, for example
    /// <c>b =&gt; b.AddOtlpExporter()</c> or <c>b =&gt; b.AddProcessor(...)</c>).
    /// </summary>
    public Action<TracerProviderBuilder>? ConfigureTracing { get; set; }

    /// <summary>
    /// Customize the meter provider builder (add readers/exporters, for example
    /// <c>b =&gt; b.AddOtlpExporter()</c>).
    /// </summary>
    public Action<MeterProviderBuilder>? ConfigureMetrics { get; set; }
}

/// <summary>One-line OpenTelemetry wiring for Elsie tracing and metrics.</summary>
public static class ElsieOpenTelemetryExtensions
{
    /// <summary>
    /// Register OpenTelemetry tracing and metrics for the built-in <c>Elsie</c> source and meter.
    /// Sane defaults create providers with no exporters (safe for tests/local); add processors or
    /// exporters with <see cref="ElsieOpenTelemetryOptions.ConfigureTracing"/> and
    /// <see cref="ElsieOpenTelemetryOptions.ConfigureMetrics"/>.
    /// </summary>
    public static IServiceCollection AddElsieOpenTelemetry(
        this IServiceCollection services,
        Action<ElsieOpenTelemetryOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(services);

        var options = new ElsieOpenTelemetryOptions();
        configure?.Invoke(options);
        services.TryAddSingleton(options);

        if (options.EnableTracing)
        {
            services.TryAddSingleton<TracerProvider>(_ =>
            {
                var builder = Sdk.CreateTracerProviderBuilder().AddSource("Elsie");
                options.ConfigureTracing?.Invoke(builder);
                return builder.Build()
                    ?? throw new InvalidOperationException("Failed to build the Elsie OpenTelemetry tracer provider.");
            });
        }

        if (options.EnableMetrics)
        {
            services.TryAddSingleton<MeterProvider>(_ =>
            {
                var builder = Sdk.CreateMeterProviderBuilder().AddMeter("Elsie");
                options.ConfigureMetrics?.Invoke(builder);
                return builder.Build()
                    ?? throw new InvalidOperationException("Failed to build the Elsie OpenTelemetry meter provider.");
            });
        }

        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<IElsieStartupValidator, ElsieOpenTelemetryStartupValidator>());
        return services;
    }

    /// <summary>
    /// Fluent one-line setup: enables tracing and metrics for the Elsie source/meter. Example:
    /// <c>app.OpenTelemetry()</c> or <c>app.OpenTelemetry(o =&gt; o.ConfigureTracing = ...)</c>.
    /// </summary>
    public static ElsieApp OpenTelemetry(this ElsieApp app, Action<ElsieOpenTelemetryOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(app);
        app.Services(s => s.AddElsieOpenTelemetry(configure));
        return app;
    }
}

internal sealed class ElsieOpenTelemetryStartupValidator : IElsieStartupValidator
{
    private readonly ElsieOpenTelemetryOptions _options;
    private readonly IServiceProvider _services;

    public ElsieOpenTelemetryStartupValidator(ElsieOpenTelemetryOptions options, IServiceProvider services)
    {
        _options = options;
        _services = services;
    }

    public void Validate(ElsieStartupContext context)
    {
        if (_options.EnableTracing)
        {
            _ = _services.GetRequiredService<TracerProvider>();
        }

        if (_options.EnableMetrics)
        {
            _ = _services.GetRequiredService<MeterProvider>();
        }
    }
}
