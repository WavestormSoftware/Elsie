namespace Elsie.Routing;

/// <summary>
/// A registered route on an <see cref="ElsieModule"/>.
/// </summary>
public sealed class RouteDescriptor
{
    private readonly List<string> _tags = [];
    private readonly List<RouteProduces> _produces = [];
    private readonly List<string> _security = [];
    private readonly List<object> _metadata = [];
    private readonly List<Endpoints.IElsieEndpointFilter> _filters = [];
    private Dictionary<string, object?>? _items;

    /// <summary>Initializes a new instance of the RouteDescriptor class.</summary>
    public RouteDescriptor(string method, string template, RouteHandler handler, ElsieModule? module = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(method);
        ArgumentException.ThrowIfNullOrWhiteSpace(template);
        Method = method.ToUpperInvariant();
        Template = NormalizeTemplate(template);
        Handler = handler ?? throw new ArgumentNullException(nameof(handler));
        Module = module;
    }

    /// <summary>Gets the method.</summary>
    public string Method { get; }
    /// <summary>Gets the template.</summary>
    public string Template { get; }
    /// <summary>Gets or sets the handler.</summary>
    public RouteHandler Handler { get; internal set; }

    /// <summary>Synchronous fast-path handler when binding and mapping complete inline.</summary>
    internal Func<ElsieContext, ElsieResult>? SyncHandler { get; set; }
    /// <summary>Gets the module.</summary>
    public ElsieModule? Module { get; }

    /// <summary>Optional unique route name for link generation and OpenAPI operationId override.</summary>
    public string? Name { get; internal set; }

    /// <summary>Friendly name of the registered handler (for tooling and route listings).</summary>
    public string? HandlerName { get; internal set; }

    /// <summary>Source file of the handler registration when debug symbols are available.</summary>
    public string? SourceFile { get; internal set; }

    /// <summary>Gets or sets the summary.</summary>
    public string? Summary { get; internal set; }
    /// <summary>Gets or sets the description.</summary>
    public string? Description { get; internal set; }
    /// <summary>Gets or sets the example.</summary>
    public object? Example { get; internal set; }
    /// <summary>Gets the tags.</summary>
    public IReadOnlyList<string> Tags => _tags;
    /// <summary>Gets or sets the accepts type.</summary>
    public Type? AcceptsType { get; internal set; }
    /// <summary>Gets or sets the accepts query type.</summary>
    public Type? AcceptsQueryType { get; internal set; }
    /// <summary>Gets the produces.</summary>
    public IReadOnlyList<RouteProduces> Produces => _produces;
    /// <summary>Gets the security.</summary>
    public IReadOnlyList<string> Security => _security;

    /// <summary>Extensibility bag for satellite packages (e.g. CORS policy name).</summary>
    public IDictionary<string, object?> Items => _items ??= new Dictionary<string, object?>(StringComparer.Ordinal);

    /// <summary>
    /// Endpoint metadata (conventions, policy requirements, filters' hints). Middleware reads it
    /// through <see cref="GetMetadata{T}"/>; OpenAPI reads the typed properties above.
    /// </summary>
    public IReadOnlyList<object> Metadata => _metadata;

    /// <summary>Filters that run around this endpoint's handler, outermost first.</summary>
    public IReadOnlyList<Endpoints.IElsieEndpointFilter> Filters => _filters;

    /// <summary>Add a metadata object to this endpoint.</summary>
    public void AddMetadata(object metadata)
    {
        ArgumentNullException.ThrowIfNull(metadata);
        _metadata.Add(metadata);
    }

    /// <summary>First metadata object assignable to <typeparamref name="T"/> (null when absent).</summary>
    public T? GetMetadata<T>()
        where T : class
    {
        foreach (var item in _metadata)
        {
            if (item is T typed)
            {
                return typed;
            }
        }

        return null;
    }

    /// <summary>All metadata objects assignable to <typeparamref name="T"/>.</summary>
    public IEnumerable<T> GetMetadataOfType<T>()
        where T : class
    {
        foreach (var item in _metadata)
        {
            if (item is T typed)
            {
                yield return typed;
            }
        }
    }

    /// <summary>Existing metadata of type <typeparamref name="T"/>, adding one from <paramref name="factory"/> if absent.</summary>
    public T GetOrAddMetadata<T>(Func<T> factory)
        where T : class
    {
        ArgumentNullException.ThrowIfNull(factory);
        if (GetMetadata<T>() is { } existing)
        {
            return existing;
        }

        var created = factory();
        _metadata.Add(created);
        return created;
    }

    /// <summary>Add a filter to this endpoint.</summary>
    public void AddFilter(Endpoints.IElsieEndpointFilter filter)
    {
        ArgumentNullException.ThrowIfNull(filter);
        _filters.Add(filter);
    }

    internal void AddTags(IEnumerable<string> tags)
    {
        foreach (var tag in tags)
        {
            if (!string.IsNullOrWhiteSpace(tag) && !_tags.Contains(tag, StringComparer.Ordinal))
            {
                _tags.Add(tag);
            }
        }
    }

    internal void AddProduces(Type type, int statusCode) =>
        _produces.Add(new RouteProduces(type, statusCode));

    internal void AddSecurity(string scheme)
    {
        if (!_security.Contains(scheme, StringComparer.Ordinal))
        {
            _security.Add(scheme);
        }
    }

    internal static string NormalizeTemplate(string template)
    {
        template = template.Trim();
        if (!template.StartsWith('/'))
        {
            template = "/" + template;
        }

        if (template.Length > 1 && template.EndsWith('/'))
        {
            template = template.TrimEnd('/');
        }

        return template;
    }
}

/// <summary>Declared response type/status metadata for OpenAPI.</summary>
public sealed class RouteProduces
{
    /// <summary>Initializes a new instance of the RouteProduces class.</summary>
    public RouteProduces(Type type, int statusCode)
    {
        Type = type ?? throw new ArgumentNullException(nameof(type));
        StatusCode = statusCode;
    }

    /// <summary>Gets the type.</summary>
    public Type Type { get; }
    /// <summary>Gets the HTTP status code.</summary>
    public int StatusCode { get; }
}

/// <summary>
/// Fluent wrapper returned from verb registration methods.
/// </summary>
public sealed class RouteBuilder
{
    internal RouteBuilder(RouteDescriptor descriptor)
    {
        Descriptor = descriptor;
    }

    /// <summary>Gets the descriptor.</summary>
    public RouteDescriptor Descriptor { get; }

    /// <summary>Named.</summary>
    public RouteBuilder Named(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        Descriptor.Name = name;
        return this;
    }

    /// <summary>With summary.</summary>
    public RouteBuilder WithSummary(string summary)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(summary);
        Descriptor.Summary = summary;
        return this;
    }

    /// <summary>With description.</summary>
    public RouteBuilder WithDescription(string description)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(description);
        Descriptor.Description = description;
        return this;
    }

    /// <summary>With tags.</summary>
    public RouteBuilder WithTags(params string[] tags)
    {
        ArgumentNullException.ThrowIfNull(tags);
        Descriptor.AddTags(tags);
        return this;
    }

    /// <summary>Accepts&lt;t&gt;.</summary>
    public RouteBuilder Accepts<T>()
    {
        Descriptor.AcceptsType = typeof(T);
        return this;
    }

    /// <summary>Declare query-string DTO shape for OpenAPI (flattened object properties → query params).</summary>
    public RouteBuilder AcceptsQuery<T>()
    {
        Descriptor.AcceptsQueryType = typeof(T);
        return this;
    }

    /// <summary>Produces&lt;t&gt;.</summary>
    public RouteBuilder Produces<T>(int statusCode = 200)
    {
        Descriptor.AddProduces(typeof(T), statusCode);
        return this;
    }

    /// <summary>With security.</summary>
    public RouteBuilder WithSecurity(string scheme)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(scheme);
        Descriptor.AddSecurity(scheme);
        return this;
    }

    /// <summary>Optional request/response example object for OpenAPI tooling.</summary>
    public RouteBuilder WithExample(object example)
    {
        ArgumentNullException.ThrowIfNull(example);
        Descriptor.Example = example;
        return this;
    }
}

/// <summary>
/// Normalized async route handler.
/// </summary>
public delegate Task<ElsieResult> RouteHandler(ElsieContext context, CancellationToken cancellationToken);
