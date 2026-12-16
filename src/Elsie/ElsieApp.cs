using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using Elsie.Endpoints;
using Elsie.Routing;
using Elsie.Web.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Elsie.Web;

/// <summary>
/// Fluent host for Elsie apps. Prefer <see cref="Run{TModule}"/> for the smallest entrypoint.
/// For Generic Host, use <see cref="ElsieHostingExtensions.UseElsie"/>.
/// </summary>
public sealed class ElsieApp : IElsieEndpointRouteBuilder
{
    private readonly string[] _args;
    private readonly IServiceCollection _services;
    private readonly bool _ownsServiceCollection;
    private readonly List<Action<IServiceCollection>> _serviceConfigs = new();
    private readonly List<Action<ElsieOptions>> _optionConfigs = new();
    private readonly List<ElsieListenOptions> _listen = new();
    private readonly ElsieEndpointRegistry _endpoints = new();
    private ElsieStaticFileOptions? _staticFiles;
    private ElsieOpenApiHostOptions? _openApi;
    private ElsieServerOptions _serverOptions = new();
    private Action<ElsieServerFeatures, IServiceProvider>? _featureSetup;
    private string _contentRoot = Directory.GetCurrentDirectory();
    private bool _quietConsole = true;
    private bool _routesOnly;
    private bool _configured;
    private bool _hostRegistered;
    private bool _configurationApplied;
    private bool _verboseRoutes;
    private ILoggerFactory? _loggerFactory;
    private IConfiguration? _configuration;
    private IHostEnvironment? _environment;
    private string? _environmentName;

    private ElsieApp(string[] args, IServiceCollection? externalServices = null)
    {
        _args = args;
        if (externalServices is null)
        {
            _services = new ServiceCollection();
            _ownsServiceCollection = true;
        }
        else
        {
            _services = externalServices;
            _ownsServiceCollection = false;
        }
    }

    /// <summary>Create an app bound to an external DI container (Generic Host).</summary>
    internal static ElsieApp CreateForHost(
        IServiceCollection services,
        IConfiguration configuration,
        IHostEnvironment? environment)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        var app = new ElsieApp(Array.Empty<string>(), services)
        {
            _configuration = configuration,
            _environment = environment
        };
        return app;
    }

    /// <summary>Build, map, and run with a single explicit module.</summary>
    public static void Run<TModule>(
        string[]? args = null,
        Action<ElsieOptions>? configure = null,
        bool quietConsole = true)
        where TModule : ElsieModule
    {
        Create(args)
            .QuietConsole(quietConsole)
            .Configure(configure ?? (_ => { }))
            .Module<TModule>()
            .Run();
    }

    /// <summary>Build and run using modules discovered via <see cref="ElsieOptions"/> scan.</summary>
    public static void Run(
        string[]? args = null,
        Action<ElsieOptions>? configure = null,
        bool quietConsole = true)
    {
        Create(args)
            .QuietConsole(quietConsole)
            .Configure(configure ?? (_ => { }))
            .Run();
    }

    /// <summary>Async variant of <see cref="Run{TModule}"/>.</summary>
    public static Task RunAsync<TModule>(
        string[]? args = null,
        Action<ElsieOptions>? configure = null,
        bool quietConsole = true,
        CancellationToken cancellationToken = default)
        where TModule : ElsieModule
    {
        return Create(args)
            .QuietConsole(quietConsole)
            .Configure(configure ?? (_ => { }))
            .Module<TModule>()
            .RunAsync(cancellationToken);
    }

    /// <summary>Async variant of scan-based Run(args).</summary>
    public static Task RunAsync(
        string[]? args = null,
        Action<ElsieOptions>? configure = null,
        bool quietConsole = true,
        CancellationToken cancellationToken = default)
    {
        return Create(args)
            .QuietConsole(quietConsole)
            .Configure(configure ?? (_ => { }))
            .RunAsync(cancellationToken);
    }

    /// <summary>Creates .</summary>
    public static ElsieApp Create(string[]? args = null) => new(args ?? []);

    /// <summary>Quiet console.</summary>
    public ElsieApp QuietConsole(bool quiet = true)
    {
        _quietConsole = quiet;
        return this;
    }

    /// <summary>
    /// When true, <c>Run</c> / <c>RunAsync</c> print the route table as JSON
    /// between protocol markers and exit without opening any listeners. The <c>elsie routes</c>
    /// command enables this automatically with <c>--elsie-routes</c> or
    /// <c>ELSIE_CLI_ROUTES=1</c>.
    /// </summary>
    public ElsieApp RoutesOnly(bool enabled = true)
    {
        _routesOnly = enabled;
        return this;
    }

    /// <summary>Content root.</summary>
    public ElsieApp ContentRoot(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        _contentRoot = Path.GetFullPath(path);
        return this;
    }

    /// <summary>
    /// Set the environment name used for startup security checks (for example Development or
    /// Production). Defaults to the Generic Host environment, then DOTNET_ENVIRONMENT /
    /// ELSIE_ENVIRONMENT, then Production.
    /// </summary>
    public ElsieApp EnvironmentName(string environmentName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(environmentName);
        _environmentName = environmentName;
        return this;
    }

    /// <summary>Module&lt;t module&gt;.</summary>
    public ElsieApp Module<TModule>() where TModule : ElsieModule
    {
        _serviceConfigs.Add(s => s.AddElsieModule<TModule>());
        return this;
    }

    /// <summary>Minimal-API endpoint sink for <c>MapGet</c>/<c>MapGroup</c> and friends.</summary>
    public ElsieEndpointRegistry EndpointRegistry => _endpoints;

    /// <summary>Map a GET endpoint (bound delegate handler) and return the app for chaining.</summary>
    public ElsieApp Get(string pattern, Delegate handler) => MapEndpoint("GET", pattern, handler);

    /// <summary>Map a POST endpoint (bound delegate handler) and return the app for chaining.</summary>
    public ElsieApp Post(string pattern, Delegate handler) => MapEndpoint("POST", pattern, handler);

    /// <summary>Map a PUT endpoint (bound delegate handler) and return the app for chaining.</summary>
    public ElsieApp Put(string pattern, Delegate handler) => MapEndpoint("PUT", pattern, handler);

    /// <summary>Map a PATCH endpoint (bound delegate handler) and return the app for chaining.</summary>
    public ElsieApp Patch(string pattern, Delegate handler) => MapEndpoint("PATCH", pattern, handler);

    /// <summary>Map a DELETE endpoint (bound delegate handler) and return the app for chaining.</summary>
    public ElsieApp Delete(string pattern, Delegate handler) => MapEndpoint("DELETE", pattern, handler);

    /// <summary>Map a HEAD endpoint (bound delegate handler) and return the app for chaining.</summary>
    public ElsieApp Head(string pattern, Delegate handler) => MapEndpoint("HEAD", pattern, handler);

    /// <summary>Map an OPTIONS endpoint (bound delegate handler) and return the app for chaining.</summary>
    public ElsieApp Options(string pattern, Delegate handler) => MapEndpoint("OPTIONS", pattern, handler);

    private ElsieApp MapEndpoint(string method, string pattern, Delegate handler)
    {
        ElsieEndpointRouteBuilderExtensions.Map(this, method, pattern, handler);
        return this;
    }

    ElsieEndpointRegistry IElsieEndpointRouteBuilder.Registry => _endpoints;

    ElsieEndpointConventions IElsieEndpointRouteBuilder.Conventions => _endpoints.Conventions;

    /// <summary>Services.</summary>
    public ElsieApp Services(Action<IServiceCollection> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        _serviceConfigs.Add(configure);
        return this;
    }

    /// <summary>Configures .</summary>
    public ElsieApp Configure(Action<ElsieOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        _optionConfigs.Add(configure);
        return this;
    }

    /// <summary>
    /// Bind <see cref="ElsieOptions"/> from configuration (e.g. the <c>Elsie</c> section).
    /// </summary>
    public ElsieApp Configure(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        _configuration = configuration;
        _optionConfigs.Add(o => configuration.Bind(o));
        return this;
    }

    /// <summary>Register a background <see cref="IHostedService"/> with the app DI container.</summary>
    public ElsieApp HostedService<TService>() where TService : class, IHostedService
    {
        _serviceConfigs.Add(s => s.AddHostedService<TService>());
        return this;
    }

    /// <summary>Listen.</summary>
    public ElsieApp Listen(string url)
    {
        _listen.Add(ElsieListenOptions.Parse(url));
        return this;
    }

    /// <summary>Listen.</summary>
    public ElsieApp Listen(string url, Action<ElsieListenOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        var options = ElsieListenOptions.Parse(url);
        configure(options);
        _listen.Add(options);
        return this;
    }

    /// <summary>Listen.</summary>
    public ElsieApp Listen(IPAddress address, int port, Action<ElsieListenOptions>? configure = null)
    {
        var options = new ElsieListenOptions { Address = address, Port = port };
        configure?.Invoke(options);
        _listen.Add(options);
        return this;
    }

    /// <summary>Static files.</summary>
    public ElsieApp StaticFiles(Action<ElsieStaticFileOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        var options = new ElsieStaticFileOptions { ContentRoot = _contentRoot };
        configure(options);
        _staticFiles = options;
        return this;
    }

    /// <summary>Opens api.</summary>
    public ElsieApp OpenApi(Action<ElsieOpenApiHostOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        var options = new ElsieOpenApiHostOptions();
        configure(options);
        _openApi = options;
        return this;
    }

    /// <summary>Configure server limits (header/body sizes, H2 concurrency, timeouts).</summary>
    public ElsieApp Server(Action<ElsieServerOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        configure(_serverOptions);
        return this;
    }

    /// <summary>
    /// Enable gzip/brotli response compression for compressible bodies. Buffered bodies below
    /// <paramref name="minBodyBytes"/> are skipped; streaming (BodyWriter) responses are
    /// compressed whenever the client negotiates an encoding (unknown length bypasses the
    /// threshold). <c>text/event-stream</c> (SSE) is left uncompressed to preserve per-event
    /// delivery.
    /// </summary>
    public ElsieApp Compression(bool enable = true, int minBodyBytes = 1024)
    {
        _serverOptions.EnableResponseCompression = enable;
        _serverOptions.CompressionMinBodyBytes = minBodyBytes;
        return this;
    }

    /// <summary>Enable HSTS on HTTPS responses with the one-year preset (subdomains included).</summary>
    public ElsieApp Hsts(Action<ElsieHstsOptions>? configure = null)
    {
        _serviceConfigs.Add(s => s.AddElsieHsts(configure));
        return this;
    }

    /// <summary>Optional Microsoft.Extensions.Logging factory for host diagnostics.</summary>
    public ElsieApp Logging(ILoggerFactory loggerFactory)
    {
        ArgumentNullException.ThrowIfNull(loggerFactory);
        _loggerFactory = loggerFactory;
        return this;
    }

    /// <summary>Configure the Development-only diagnostics page (for example disable it).</summary>
    public ElsieApp DevErrorPage(Action<ElsieDevErrorPageOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        _optionConfigs.Add(o => configure(o.DevErrorPage));
        return this;
    }

    /// <summary>Configure the clean startup block (disable it, or enable the verbose route table).</summary>
    public ElsieApp Startup(Action<ElsieStartupOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        configure(_serverOptions.Startup);
        return this;
    }

    /// <summary>Extension hook for packages (Auth, CORS, Views) to wire host features and DI.</summary>
    public ElsieApp Use(Action<ElsieApp, IServiceCollection> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        _serviceConfigs.Add(s => configure(this, s));
        return this;
    }

    /// <summary>
    /// Add an inline middleware component to the application pipeline. Pre-logic runs FIFO in
    /// registration order; code after <c>await next(context)</c> runs LIFO on the way back out.
    /// Short-circuit by setting <see cref="ElsieContext.Result"/> and returning without calling next.
    /// </summary>
    public ElsieApp Use(Func<ElsieContext, Middleware.ElsieMiddlewareDelegate, Task> middleware)
    {
        ArgumentNullException.ThrowIfNull(middleware);
        _serviceConfigs.Add(s => s.AddSingleton(
            new ElsieMiddlewareSetup(p => p.Use(middleware))));
        return this;
    }

    /// <summary>Add a DI-resolved middleware component (per-request scope) to the application pipeline.</summary>
    public ElsieApp Use<TMiddleware>()
        where TMiddleware : class, Middleware.IElsieMiddleware
    {
        _serviceConfigs.Add(s =>
        {
            s.AddSingleton(new ElsieMiddlewareSetup(p => p.Use<TMiddleware>()));
            s.TryAddSingleton<TMiddleware>();
        });
        return this;
    }

    internal void SetFeatureSetup(Action<ElsieServerFeatures, IServiceProvider> setup)
    {
        var prior = _featureSetup;
        _featureSetup = prior is null
            ? setup
            : (f, sp) =>
            {
                prior(f, sp);
                setup(f, sp);
            };
    }

    internal void RegisterFeatureSetup(Action<ElsieServerFeatures, IServiceProvider> setup) =>
        SetFeatureSetup(setup);

    /// <summary>Runs .</summary>
    public void Run()
    {
        RunHostAsync(CancellationToken.None).GetAwaiter().GetResult();
    }

    /// <summary>Runs async.</summary>
    public Task RunAsync(CancellationToken cancellationToken = default) =>
        RunHostAsync(cancellationToken);

    private async Task RunHostAsync(CancellationToken cancellationToken)
    {
        if (ShouldListRoutes())
        {
            using var services = BuildRootServices();
            WriteRoutes(services);
            await Task.CompletedTask.ConfigureAwait(false);
            return;
        }

        await using var host = BuildServer();
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        Console.CancelKeyPress += (_, e) =>
        {
            e.Cancel = true;
            linked.Cancel();
        };

        await host.RunAsync(linked.Token).ConfigureAwait(false);
    }

    internal bool ShouldListRoutes() =>
        _routesOnly
        || _args.Contains(ElsieRouteListingProtocol.Argument, StringComparer.Ordinal)
        || string.Equals(
            System.Environment.GetEnvironmentVariable(ElsieRouteListingProtocol.EnvironmentVariable),
            "1",
            StringComparison.Ordinal);

    internal void WriteRoutes(IServiceProvider services)
    {
        ValidateStartup(services);
        var routes = services.GetRequiredService<RouteTable>().Routes;
        var rows = routes.Select(static r => new RouteListingRow(
            r.Method,
            r.Template,
            r.HandlerName ?? "handler",
            r.SourceFile)).ToArray();
        var json = JsonSerializer.Serialize(rows, s_routeJsonOptions);
        Console.WriteLine(ElsieRouteListingProtocol.BeginMarker);
        Console.WriteLine(json);
        Console.WriteLine(ElsieRouteListingProtocol.EndMarker);
    }

    private static readonly JsonSerializerOptions s_routeJsonOptions = new(JsonSerializerDefaults.Web);

    private sealed record RouteListingRow(string Method, string Path, string Handler, string? File);

    /// <summary>Build a runnable server without blocking (tests).</summary>
    public async Task<ElsieTestServer> StartAsync(CancellationToken cancellationToken = default)
    {
        var server = BuildServer();
        await server.StartAsync(cancellationToken).ConfigureAwait(false);
        return new ElsieTestServer(server);
    }

    /// <summary>
    /// Adds the terminal static-file middleware ahead of user middleware so static files
    /// short-circuit before routes (legacy pre-dispatch behavior).
    /// </summary>
    private void RegisterStaticMiddleware(IServiceCollection services)
    {
        if (_staticFiles is null)
        {
            return;
        }

        services.AddSingleton(new ElsieMiddlewareSetup(
            p => p.Use(new Hosting.StaticFileMiddleware(_staticFiles, _contentRoot))));
    }

    /// <summary>
    /// Registers <see cref="IOptionsMonitor{T}"/> bindings for the host server options
    /// (seeded from the app instance, optionally bound from the <c>Elsie:Server</c> config
    /// section) so safe knobs — timeouts, limits, compression, LogRequests — can hot reload.
    /// </summary>
    private void RegisterOptionsReload(IServiceCollection services)
    {
        services.AddOptions<ElsieServerOptions>().Configure(o => o.CopyFrom(_serverOptions));
        if (_configuration is not null)
        {
            services.AddOptions<ElsieServerOptions>().BindConfiguration("Elsie:Server");
            services.AddOptions<ElsieServerOptions>().Configure(o =>
            {
                var startup = _configuration.GetSection("Elsie:Startup");
                if (!startup.Exists())
                {
                    return;
                }

                if (bool.TryParse(startup["Enabled"], out var enabled))
                {
                    o.Startup.Enabled = enabled;
                }

                var verbose = startup["VerboseRoutes"] ?? startup["Verbose"];
                if (bool.TryParse(verbose, out var verboseRoutes))
                {
                    o.Startup.VerboseRoutes = verboseRoutes;
                }
            });
        }
    }

    /// <summary>Applies config values (initial + reloads) onto the live options instances consumers already hold.</summary>
    private void WireOptionsReload(IServiceProvider sp)
    {
        var serverMonitor = sp.GetService<IOptionsMonitor<ElsieServerOptions>>();
        if (serverMonitor is not null)
        {
            serverMonitor.OnChange(updated => _serverOptions.CopyFrom(updated));
            _serverOptions.CopyFrom(serverMonitor.CurrentValue);
        }
    }

    /// <summary>Wire DI + hosted service into a Generic Host container (called by <see cref="ElsieHostingExtensions"/>).</summary>
    internal void RegisterWithHost(
        IServiceCollection services,
        IConfiguration configuration,
        IHostEnvironment? environment)
    {
        if (_hostRegistered)
        {
            return;
        }

        _hostRegistered = true;
        _configuration = configuration;
        _environment = environment;
        ApplyConfigurationDefaults();

        services.AddSingleton(this);
        var effectiveEnvironment = EffectiveEnvironmentName;
        services.AddElsie(o =>
        {
            o.EnvironmentName = effectiveEnvironment;
            if (string.Equals(effectiveEnvironment, "Development", StringComparison.OrdinalIgnoreCase))
            {
                o.ShowExceptionDetails = true;
            }

            foreach (var cfg in _optionConfigs)
            {
                cfg(o);
            }
        });
        RegisterOptionsReload(services);
        RegisterStaticMiddleware(services);

        foreach (var cfg in _serviceConfigs)
        {
            cfg(services);
        }

        services.AddSingleton(_endpoints);

        services.AddSingleton<ElsieServerFeatures>(sp =>
        {
            var features = new ElsieServerFeatures
            {
                StaticFiles = _staticFiles,
                OpenApi = _openApi,
                ContentRoot = _contentRoot
            };
            _featureSetup?.Invoke(features, sp);
            var routes = sp.GetRequiredService<Routing.RouteTable>();
            features.WarmOpenApi(routes);
            return features;
        });

        services.AddHostedService<ElsieHostedService>();
    }

    /// <summary>Build server from an already-built root <see cref="IServiceProvider"/> (Generic Host).</summary>
    internal ElsieServer BuildServerFromProvider(IServiceProvider sp, bool ownsServices)
    {
        EnsureConfigured();
        var endpoints = ResolveEndpoints();
        ValidateStartup(sp);
        var dispatcher = sp.GetRequiredService<ElsieDispatcher>();
        WireOptionsReload(sp);
        var features = sp.GetRequiredService<ElsieServerFeatures>();

        var configuredLoggerFactory = _loggerFactory ?? sp.GetService<ILoggerFactory>();
        var hasExternalLogger = configuredLoggerFactory is not null;
        var loggerFactory = configuredLoggerFactory ?? NullLoggerFactory.Instance;
        var configuration = _configuration ?? sp.GetService<IConfiguration>();
        if (_verboseRoutes)
        {
            _serverOptions.Startup.VerboseRoutes = true;
        }

        var console = _quietConsole
            ? new ElsieConsoleOutput(
                minimumLevel: ElsieConsoleOutput.ResolveMinimumLevel(
                    configuration,
                    hasExternalLogger ? loggerFactory : null,
                    "Elsie"))
            : null;

        return new ElsieServer(
            sp,
            dispatcher,
            features,
            endpoints,
            _serverOptions,
            log: null,
            loggerFactory,
            ownsServices,
            console,
            hasExternalLogger,
            configuration);
    }

    private ServiceProvider BuildRootServices()
    {
        EnsureConfigured();
        ApplyConfigurationDefaults();

        var effectiveEnvironment = EffectiveEnvironmentName;
        _services.AddElsie(o =>
        {
            o.EnvironmentName = effectiveEnvironment;
            if (string.Equals(effectiveEnvironment, "Development", StringComparison.OrdinalIgnoreCase))
            {
                o.ShowExceptionDetails = true;
            }

            foreach (var cfg in _optionConfigs)
            {
                cfg(o);
            }
        });
        RegisterOptionsReload(_services);
        RegisterStaticMiddleware(_services);
        _services.AddSingleton(_endpoints);

        foreach (var cfg in _serviceConfigs)
        {
            cfg(_services);
        }

        if (!_ownsServiceCollection)
        {
            throw new InvalidOperationException(
                "Cannot BuildServer() on a host-bound ElsieApp. Use Generic Host RunAsync instead.");
        }

        if (_configuration is not null && !_services.Any(d => d.ServiceType == typeof(IConfiguration)))
        {
            _services.AddSingleton(_configuration);
        }

        return ((ServiceCollection)_services).BuildServiceProvider(new ServiceProviderOptions
        {
            ValidateScopes = true,
            ValidateOnBuild = true
        });
    }

    private ElsieServer BuildServer()
    {
        EnsureConfigured();
        ApplyConfigurationDefaults();
        var endpoints = ResolveEndpoints();
        var sp = BuildRootServices();

        ValidateStartup(sp);
        var dispatcher = sp.GetRequiredService<ElsieDispatcher>();
        var features = new ElsieServerFeatures
        {
            StaticFiles = _staticFiles,
            OpenApi = _openApi,
            ContentRoot = _contentRoot
        };
        _featureSetup?.Invoke(features, sp);
        WireOptionsReload(sp);

        var configuredLoggerFactory = _loggerFactory;
        var hasExternalLogger = configuredLoggerFactory is not null;
        var loggerFactory = configuredLoggerFactory ?? NullLoggerFactory.Instance;
        if (_verboseRoutes)
        {
            _serverOptions.Startup.VerboseRoutes = true;
        }

        var console = _quietConsole
            ? new ElsieConsoleOutput(
                minimumLevel: ElsieConsoleOutput.ResolveMinimumLevel(
                    _configuration,
                    hasExternalLogger ? loggerFactory : null,
                    "Elsie"))
            : null;

        return new ElsieServer(
            sp,
            dispatcher,
            features,
            endpoints,
            _serverOptions,
            log: null,
            loggerFactory,
            ownsServices: true,
            console,
            hasExternalLogger,
            _configuration);
    }

    private List<ElsieListenOptions> ResolveEndpoints()
    {
        if (_listen.Count > 0)
        {
            return _listen;
        }

        return new List<ElsieListenOptions> { ElsieListenOptions.Parse("http://127.0.0.1:5000") };
    }

    internal string ResolvedEnvironmentName => EffectiveEnvironmentName;

    internal string EffectiveEnvironmentName =>
        _environmentName
        ?? _environment?.EnvironmentName
        ?? System.Environment.GetEnvironmentVariable("DOTNET_ENVIRONMENT")
        ?? System.Environment.GetEnvironmentVariable("ELSIE_ENVIRONMENT")
        ?? "Production";

    private void ValidateStartup(IServiceProvider sp)
    {
        var context = new ElsieStartupContext(EffectiveEnvironmentName);
        foreach (var validator in sp.GetServices<IElsieStartupValidator>())
        {
            validator.Validate(context);
        }
    }

    private void ApplyConfigurationDefaults()
    {
        if (_configurationApplied || _configuration is null)
        {
            return;
        }

        _configurationApplied = true;

        // Bind ElsieOptions section once if present.
        var section = _configuration.GetSection("Elsie");
        if (section.Exists())
        {
            _optionConfigs.Insert(0, o => section.Bind(o));
        }

        // Listen URLs: Elsie:Urls or urls (host-style).
        if (_listen.Count == 0)
        {
            var urls = _configuration["Elsie:Urls"] ?? _configuration["urls"];
            if (!string.IsNullOrWhiteSpace(urls))
            {
                foreach (var url in urls.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                {
                    _listen.Add(ElsieListenOptions.Parse(url));
                }
            }
        }
    }

    private void EnsureConfigured()
    {
        if (_configured)
        {
            return;
        }

        _configured = true;
        _verboseRoutes = _args.Any(static a => a is "--verbose" or "-v");
        // Parse simple --urls from args if present and no Listen calls
        if (_listen.Count == 0)
        {
            for (var i = 0; i < _args.Length; i++)
            {
                if (_args[i] is "--urls" or "--url" && i + 1 < _args.Length)
                {
                    foreach (var url in _args[i + 1].Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                    {
                        _listen.Add(ElsieListenOptions.Parse(url));
                    }
                }
                else if (_args[i].StartsWith("--urls=", StringComparison.Ordinal))
                {
                    var value = _args[i]["--urls=".Length..];
                    foreach (var url in value.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                    {
                        _listen.Add(ElsieListenOptions.Parse(url));
                    }
                }
            }
        }
    }
}

/// <summary>Running server handle for tests (loopback HttpClient).</summary>
public sealed class ElsieTestServer : IAsyncDisposable
{
    private readonly ElsieServer _server;
    private HttpClient? _client;

    internal ElsieTestServer(ElsieServer server)
    {
        _server = server;
    }

    /// <summary>Gets the endpoints.</summary>
    public IReadOnlyList<IPEndPoint> Endpoints => _server.BoundEndpoints;

    /// <summary>Unix domain socket paths the server is listening on (if any).</summary>
    public IReadOnlyList<string> UnixSocketPaths => _server.BoundUnixSocketPaths;

    /// <summary>Creates client.</summary>
    public HttpClient CreateClient()
    {
        if (_client is not null)
        {
            return _client;
        }

        var ep = _server.BoundEndpoints[0];
        var host = ep.Address.Equals(IPAddress.Any) || ep.Address.Equals(IPAddress.IPv6Any)
            ? "127.0.0.1"
            : ep.Address.ToString();
        if (ep.Address.AddressFamily == AddressFamily.InterNetworkV6 &&
            !ep.Address.Equals(IPAddress.IPv6Any))
        {
            host = $"[{ep.Address}]";
        }

        // Prefer https when the bound endpoint came from an https Listen URL.
        // ElsieServer only exposes IPEndPoint — detect via ServerCertificateCustomValidationCallback always-allow for loopback tests.
        var scheme = "http";
        var handler = new HttpClientHandler { UseCookies = true };
        _client = new HttpClient(handler)
        {
            BaseAddress = new Uri($"{scheme}://{host}:{ep.Port}/")
        };
        return _client;
    }

    /// <summary>Create a client for HTTPS loopback tests (accepts any server certificate).</summary>
    public HttpClient CreateHttpsClient()
    {
        var ep = _server.BoundEndpoints[0];
        var host = ep.Address.Equals(IPAddress.Any) || ep.Address.Equals(IPAddress.IPv6Any)
            ? "127.0.0.1"
            : ep.Address.ToString();
        if (ep.Address.AddressFamily == AddressFamily.InterNetworkV6 &&
            !ep.Address.Equals(IPAddress.IPv6Any))
        {
            host = $"[{ep.Address}]";
        }

        var handler = new HttpClientHandler
        {
            UseCookies = true,
            ServerCertificateCustomValidationCallback = static (_, _, _, _) => true
        };
        return new HttpClient(handler)
        {
            BaseAddress = new Uri($"https://{host}:{ep.Port}/")
        };
    }

    /// <summary>Releases resources held by the instance.</summary>
    public async ValueTask DisposeAsync()
    {
        _client?.Dispose();
        await _server.DisposeAsync().ConfigureAwait(false);
    }
}
