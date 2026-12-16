using System.Reflection;
using System.Text;
using System.Text.Json;

namespace Elsie.Mcp;

internal sealed class AgentData
{
    private AgentData(string version, string source, DocStore docs, ApiStore api, TemplateStore templates)
    {
        Version = version;
        Source = source;
        Docs = docs;
        Api = api;
        Templates = templates;
    }

    public string Version { get; }
    public string Source { get; }
    public DocStore Docs { get; }
    public ApiStore Api { get; }
    public TemplateStore Templates { get; }
    public string DataVersionNote => $"Data version: {Version} (built from docs/ and the Release assemblies at package build).";

    public static AgentData Load()
    {
        var assembly = typeof(AgentData).Assembly;
        var docs = DocStore.Load(assembly);
        var templates = TemplateStore.Load(assembly);

        using var apiStream = assembly.GetManifestResourceStream("Elsie.Mcp.Data.api.json")
            ?? throw new InvalidOperationException("Missing embedded Elsie MCP API data (Elsie.Mcp.Data.api.json).");
        var data = JsonSerializer.Deserialize<ApiData>(apiStream, ApiJson.Options)
            ?? throw new InvalidOperationException("Could not read the embedded Elsie MCP API data.");
        var version = string.IsNullOrWhiteSpace(data.Version) ? "0.0.0" : data.Version;
        var source = string.IsNullOrWhiteSpace(data.Source) ? "docs/ and built assemblies" : data.Source;
        return new AgentData(version, source, docs, new ApiStore(data), templates);
    }
}

internal static class ApiJson
{
    public static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
    };
}

internal sealed class ApiData
{
    public string Version { get; set; } = string.Empty;
    public string Source { get; set; } = string.Empty;
    public List<ApiTypeData> Types { get; set; } = [];
}

internal sealed class ApiTypeData
{
    public string Namespace { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string FullName { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public string Kind { get; set; } = string.Empty;
    public string Signature { get; set; } = string.Empty;
    public string Summary { get; set; } = string.Empty;
    public string Remarks { get; set; } = string.Empty;
    public string PagePath { get; set; } = string.Empty;
    public string AssemblyName { get; set; } = string.Empty;
    public List<ApiTypeParameterData> TypeParameters { get; set; } = [];
    public List<ApiMemberData> Members { get; set; } = [];
}

internal sealed class ApiTypeParameterData
{
    public string Name { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
}

internal sealed class ApiMemberData
{
    public string Kind { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Signature { get; set; } = string.Empty;
    public string Summary { get; set; } = string.Empty;
    public string Remarks { get; set; } = string.Empty;
    public string Returns { get; set; } = string.Empty;
    public string XmlDocId { get; set; } = string.Empty;
    public string Anchor { get; set; } = string.Empty;
    public List<ApiParameterData> Parameters { get; set; } = [];
    public List<ApiExceptionData> Exceptions { get; set; } = [];
}

internal sealed class ApiParameterData
{
    public string Name { get; set; } = string.Empty;
    public string Type { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public bool Optional { get; set; }
}

internal sealed class ApiExceptionData
{
    public string Type { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
}

internal sealed class ToolExecutionException : Exception
{
    public ToolExecutionException(string message) : base(message)
    {
    }
}

internal sealed class ToolInvalidParamsException : Exception
{
    public ToolInvalidParamsException(string message) : base(message)
    {
    }
}

internal static class ResourceReader
{
    public static string ReadText(Assembly assembly, string resourceName)
    {
        using var stream = assembly.GetManifestResourceStream(resourceName)
            ?? throw new InvalidOperationException($"Missing embedded resource '{resourceName}'.");
        using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        return reader.ReadToEnd().Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
    }
}
