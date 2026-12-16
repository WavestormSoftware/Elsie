using System.Text.Json;
using System.Text.Json.Nodes;

namespace Elsie.Mcp;

internal sealed class McpServer
{
    public static readonly string[] SupportedProtocolVersions =
    [
        "2025-11-25",
        "2025-06-18",
        "2025-03-26",
        "2024-11-05",
    ];

    private readonly AgentData _data;
    private readonly IReadOnlyList<ToolDefinition> _tools;

    public McpServer(AgentData data)
    {
        _data = data;
        _tools = ToolCatalog.BuildTools(data.DataVersionNote);
    }

    public string? HandleLine(string line)
    {
        JsonNode? node;
        try
        {
            node = JsonNode.Parse(line);
        }
        catch (JsonException)
        {
            return ErrorResponse(null, -32700, "Parse error: the message is not valid JSON.");
        }

        if (node is not JsonObject request)
        {
            return ErrorResponse(null, -32600, "Invalid Request: expected a JSON-RPC 2.0 object.");
        }

        var hasId = request.TryGetPropertyValue("id", out var idNode);
        if (!request.TryGetPropertyValue("method", out var methodNode)
            || methodNode is not JsonValue methodValue
            || !methodValue.TryGetValue<string>(out var method)
            || string.IsNullOrWhiteSpace(method))
        {
            return hasId
                ? ErrorResponse(idNode, -32600, "Invalid Request: missing or invalid 'method'.")
                : null;
        }

        if (!hasId)
        {
            // JSON-RPC notifications (including notifications/initialized and notifications/cancelled) never get a response.
            return null;
        }

        var parameters = request.TryGetPropertyValue("params", out var paramsNode) ? paramsNode as JsonObject : null;
        try
        {
            return method switch
            {
                "initialize" => SuccessResponse(idNode, HandleInitialize(parameters)),
                "ping" => SuccessResponse(idNode, new JsonObject()),
                "tools/list" => SuccessResponse(idNode, HandleToolsList()),
                "tools/call" => HandleToolsCall(idNode, parameters),
                _ => ErrorResponse(idNode, -32601, $"Method not found: {method}"),
            };
        }
        catch (ToolInvalidParamsException ex)
        {
            return ErrorResponse(idNode, -32602, ex.Message);
        }
    }

    private JsonObject HandleInitialize(JsonObject? parameters)
    {
        var requested = GetOptionalString(parameters, "protocolVersion");
        var protocolVersion = requested is not null && SupportedProtocolVersions.Contains(requested, StringComparer.Ordinal)
            ? requested
            : SupportedProtocolVersions[0];

        return new JsonObject
        {
            ["protocolVersion"] = protocolVersion,
            ["capabilities"] = new JsonObject
            {
                ["tools"] = new JsonObject
                {
                    ["listChanged"] = false,
                },
            },
            ["serverInfo"] = new JsonObject
            {
                ["name"] = "elsie",
                ["version"] = _data.Version,
            },
            ["instructions"] =
                "Elsie is a standalone .NET 10 HTTP module framework (not ASP.NET). Use elsie_route_examples or the bundled docs to write Elsie code. "
                + _data.DataVersionNote,
        };
    }

    private JsonObject HandleToolsList()
    {
        var tools = new JsonArray();
        foreach (var tool in _tools)
        {
            tools.Add(new JsonObject
            {
                ["name"] = tool.Name,
                ["description"] = tool.Description,
                ["inputSchema"] = tool.InputSchema.DeepClone(),
            });
        }

        return new JsonObject { ["tools"] = tools };
    }

    private string HandleToolsCall(JsonNode? idNode, JsonObject? parameters)
    {
        if (parameters is null)
        {
            return ErrorResponse(idNode, -32602, "Invalid params: 'params' must be an object with a tool 'name' and optional 'arguments'.");
        }

        var name = GetOptionalString(parameters, "name");
        if (string.IsNullOrWhiteSpace(name))
        {
            return ErrorResponse(idNode, -32602, "Invalid params: tool 'name' is required.");
        }

        var tool = _tools.FirstOrDefault(candidate => string.Equals(candidate.Name, name, StringComparison.Ordinal));
        if (tool is null)
        {
            return ErrorResponse(idNode, -32602, $"Unknown tool '{name}'. Call tools/list to see available tools.");
        }

        JsonObject arguments;
        if (!parameters.TryGetPropertyValue("arguments", out var argumentsNode) || argumentsNode is null)
        {
            arguments = [];
        }
        else if (argumentsNode is JsonObject argumentObject)
        {
            arguments = argumentObject;
        }
        else
        {
            return ErrorResponse(idNode, -32602, "Invalid params: 'arguments' must be an object.");
        }

        try
        {
            var (text, isError) = ExecuteTool(tool.Name, arguments);
            return SuccessResponse(idNode, ToolResult(text, isError));
        }
        catch (ToolInvalidParamsException ex)
        {
            return ErrorResponse(idNode, -32602, ex.Message);
        }
        catch (ToolExecutionException ex)
        {
            return SuccessResponse(idNode, ToolResult("Error: " + ex.Message, isError: true));
        }
        catch (Exception ex) when (ex is InvalidOperationException or FormatException or ArgumentException)
        {
            return SuccessResponse(idNode, ToolResult("Error: " + ex.Message, isError: true));
        }
    }

    private (string Text, bool IsError) ExecuteTool(string name, JsonObject arguments)
    {
        switch (name)
        {
            case "elsie_search_docs":
                {
                    EnsureOnlyKeys(arguments, "query", "limit");
                    var query = RequiredString(arguments, "query");
                    var limit = OptionalLimit(arguments);
                    return (_data.Docs.Search(query, limit ?? 5), false);
                }
            case "elsie_get_doc":
                {
                    EnsureOnlyKeys(arguments, "path");
                    var path = RequiredString(arguments, "path");
                    var page = _data.Docs.FindPage(path)
                        ?? throw new ToolExecutionException($"Documentation page '{path}' was not found. Use elsie_search_docs to find a valid path, for example docs/guide/routing-and-handlers.md.");
                    return (page.Markdown.TrimEnd('\n') + "\n", false);
                }
            case "elsie_search_api":
                {
                    EnsureOnlyKeys(arguments, "query");
                    var query = RequiredString(arguments, "query");
                    return (_data.Api.Search(query), false);
                }
            case "elsie_get_api":
                {
                    EnsureOnlyKeys(arguments, "typeName");
                    var typeName = RequiredString(arguments, "typeName");
                    return (_data.Api.GetApi(typeName), false);
                }
            case "elsie_scaffold":
                {
                    EnsureOnlyKeys(arguments, "template", "name");
                    var template = RequiredString(arguments, "template");
                    if (template is not ("elsie" or "elsie-api"))
                    {
                        throw new ToolInvalidParamsException("Argument 'template' must be 'elsie' or 'elsie-api'.");
                    }

                    var appName = RequiredString(arguments, "name");
                    if (TemplateStore.ValidateName(appName) is { } nameError)
                    {
                        throw new ToolInvalidParamsException(nameError);
                    }

                    return (_data.Templates.Scaffold(template, appName), false);
                }
            case "elsie_route_examples":
                {
                    EnsureOnlyKeys(arguments);
                    return (_data.Docs.BuildRouteExamples(_data.DataVersionNote), false);
                }
            default:
                throw new ToolInvalidParamsException($"Unknown tool '{name}'.");
        }
    }

    private static string RequiredString(JsonObject arguments, string name)
    {
        if (!arguments.TryGetPropertyValue(name, out var node)
            || node is not JsonValue value
            || !value.TryGetValue<string>(out var text)
            || string.IsNullOrWhiteSpace(text))
        {
            throw new ToolInvalidParamsException($"Invalid params: argument '{name}' is required and must be a non-empty string.");
        }

        return text.Trim();
    }

    private static int? OptionalLimit(JsonObject arguments)
    {
        if (!arguments.TryGetPropertyValue("limit", out var node) || node is null)
        {
            return null;
        }

        if (node is not JsonValue value || !value.TryGetValue<int>(out var limit))
        {
            throw new ToolInvalidParamsException("Invalid params: argument 'limit' must be an integer between 1 and 20.");
        }

        if (limit is < 1 or > 20)
        {
            throw new ToolInvalidParamsException("Invalid params: argument 'limit' must be between 1 and 20.");
        }

        return limit;
    }

    private static string? GetOptionalString(JsonObject? obj, string name)
    {
        if (obj is null || !obj.TryGetPropertyValue(name, out var node) || node is not JsonValue value)
        {
            return null;
        }

        return value.TryGetValue<string>(out var text) ? text : null;
    }

    private static void EnsureOnlyKeys(JsonObject arguments, params string[] allowed)
    {
        foreach (var pair in arguments)
        {
            if (!allowed.Contains(pair.Key, StringComparer.Ordinal))
            {
                throw new ToolInvalidParamsException($"Invalid params: unknown argument '{pair.Key}'.");
            }
        }
    }

    private static JsonObject ToolResult(string text, bool isError) =>
        new()
        {
            ["content"] = new JsonArray
            {
                new JsonObject
                {
                    ["type"] = "text",
                    ["text"] = text,
                },
            },
            ["isError"] = isError,
        };

    private static string SuccessResponse(JsonNode? id, JsonNode result) =>
        new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["id"] = id?.DeepClone(),
            ["result"] = result,
        }.ToJsonString();

    private static string ErrorResponse(JsonNode? id, int code, string message) =>
        new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["id"] = id?.DeepClone(),
            ["error"] = new JsonObject
            {
                ["code"] = code,
                ["message"] = message,
            },
        }.ToJsonString();
}
