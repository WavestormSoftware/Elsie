using System.Text.Json;
using System.Text.Json.Nodes;
using Xunit;

namespace Elsie.Mcp.Tests;

public class McpServerTests
{
    private static readonly Lazy<AgentData> s_data = new(AgentData.Load);
    private static McpServer CreateServer() => new(s_data.Value);

    private static JsonObject Call(McpServer server, int id, string tool, JsonObject? arguments)
    {
        var request = new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["id"] = id,
            ["method"] = "tools/call",
            ["params"] = new JsonObject
            {
                ["name"] = tool,
                ["arguments"] = arguments ?? [],
            },
        };
        var response = server.HandleLine(request.ToJsonString());
        Assert.NotNull(response);
        return Assert.IsType<JsonObject>(JsonNode.Parse(response!));
    }

    private static JsonObject ToolResult(JsonObject response)
    {
        Assert.Null(response["error"]);
        var result = Assert.IsType<JsonObject>(response["result"]);
        Assert.False(result["isError"]!.GetValue<bool>());
        return result;
    }

    private static string ToolText(JsonObject response)
    {
        var result = ToolResult(response);
        var content = Assert.IsType<JsonArray>(result["content"]);
        var first = Assert.IsType<JsonObject>(content[0]);
        return first["text"]!.GetValue<string>();
    }

    private static JsonObject ToolError(JsonObject response)
    {
        Assert.Null(response["error"]);
        var result = Assert.IsType<JsonObject>(response["result"]);
        Assert.True(result["isError"]!.GetValue<bool>());
        var content = Assert.IsType<JsonArray>(result["content"]);
        var first = Assert.IsType<JsonObject>(content[0]);
        Assert.Equal("text", first["type"]!.GetValue<string>());
        Assert.StartsWith("Error:", first["text"]!.GetValue<string>(), StringComparison.Ordinal);
        return result;
    }

    private static void AssertInvalidParams(JsonObject response)
    {
        var error = Assert.IsType<JsonObject>(response["error"]);
        Assert.Equal(-32602, error["code"]!.GetValue<int>());
        Assert.False(string.IsNullOrWhiteSpace(error["message"]!.GetValue<string>()));
    }

    [Fact]
    public void Initialize_handshake_and_notifications_work()
    {
        var server = CreateServer();
        var response = server.HandleLine(
            "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"initialize\",\"params\":{\"protocolVersion\":\"2025-06-18\",\"capabilities\":{},\"clientInfo\":{\"name\":\"test\",\"version\":\"1\"}}}");
        Assert.NotNull(response);
        using var document = JsonDocument.Parse(response!);
        var root = document.RootElement;
        Assert.Equal("2.0", root.GetProperty("jsonrpc").GetString());
        Assert.Equal(1, root.GetProperty("id").GetInt32());
        var result = root.GetProperty("result");
        Assert.Equal("2025-06-18", result.GetProperty("protocolVersion").GetString());
        Assert.True(result.GetProperty("capabilities").GetProperty("tools").ValueKind == JsonValueKind.Object);
        Assert.Equal("elsie", result.GetProperty("serverInfo").GetProperty("name").GetString());
        Assert.Contains("0.6.0-beta.1", result.GetProperty("serverInfo").GetProperty("version").GetString(), StringComparison.Ordinal);
        Assert.Contains("Elsie", result.GetProperty("instructions").GetString(), StringComparison.Ordinal);

        Assert.Null(server.HandleLine("{\"jsonrpc\":\"2.0\",\"method\":\"notifications/initialized\"}"));
        Assert.Null(server.HandleLine("{\"jsonrpc\":\"2.0\",\"method\":\"notifications/cancelled\",\"params\":{\"requestId\":1}}"));

        var ping = server.HandleLine("{\"jsonrpc\":\"2.0\",\"id\":2,\"method\":\"ping\"}");
        Assert.NotNull(ping);
        using var pingDoc = JsonDocument.Parse(ping!);
        Assert.Equal(JsonValueKind.Object, pingDoc.RootElement.GetProperty("result").ValueKind);
    }

    [Fact]
    public void Initialize_supports_all_protocol_versions_and_falls_back()
    {
        var server = CreateServer();
        foreach (var version in McpServer.SupportedProtocolVersions)
        {
            var response = server.HandleLine(
                $"{{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"initialize\",\"params\":{{\"protocolVersion\":\"{version}\"}}}}");
            using var document = JsonDocument.Parse(response!);
            Assert.Equal(version, document.RootElement.GetProperty("result").GetProperty("protocolVersion").GetString());
        }

        var fallback = server.HandleLine(
            "{\"jsonrpc\":\"2.0\",\"id\":2,\"method\":\"initialize\",\"params\":{\"protocolVersion\":\"1999-01-01\"}}");
        using var fallbackDoc = JsonDocument.Parse(fallback!);
        Assert.Equal(McpServer.SupportedProtocolVersions[0], fallbackDoc.RootElement.GetProperty("result").GetProperty("protocolVersion").GetString());
    }

    [Fact]
    public void Protocol_errors_have_jsonrpc_codes()
    {
        var server = CreateServer();
        var parseError = server.HandleLine("{not json");
        Assert.NotNull(parseError);
        using (var document = JsonDocument.Parse(parseError!))
        {
            Assert.Equal(-32700, document.RootElement.GetProperty("error").GetProperty("code").GetInt32());
            Assert.Equal(JsonValueKind.Null, document.RootElement.GetProperty("id").ValueKind);
        }

        var invalid = server.HandleLine("[]");
        Assert.NotNull(invalid);
        using (var document = JsonDocument.Parse(invalid!))
        {
            Assert.Equal(-32600, document.RootElement.GetProperty("error").GetProperty("code").GetInt32());
        }

        var unknownMethod = server.HandleLine("{\"jsonrpc\":\"2.0\",\"id\":5,\"method\":\"does/not/exist\"}");
        Assert.NotNull(unknownMethod);
        using (var document = JsonDocument.Parse(unknownMethod!))
        {
            Assert.Equal(-32601, document.RootElement.GetProperty("error").GetProperty("code").GetInt32());
            Assert.Equal(5, document.RootElement.GetProperty("id").GetInt32());
        }

        var unknownTool = Call(server, 6, "nope", []);
        AssertInvalidParams(unknownTool);
    }

    [Fact]
    public void Tools_list_has_expected_names_and_schemas()
    {
        var server = CreateServer();
        var response = server.HandleLine("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"tools/list\"}");
        Assert.NotNull(response);
        using var document = JsonDocument.Parse(response!);
        var tools = document.RootElement.GetProperty("result").GetProperty("tools").EnumerateArray().ToArray();
        var names = tools.Select(tool => tool.GetProperty("name").GetString() ?? string.Empty).ToArray();
        Assert.Equal(
            [
                "elsie_search_docs",
                "elsie_get_doc",
                "elsie_search_api",
                "elsie_get_api",
                "elsie_scaffold",
                "elsie_route_examples",
            ],
            names);

        foreach (var tool in tools)
        {
            Assert.False(string.IsNullOrWhiteSpace(tool.GetProperty("description").GetString()));
            Assert.Contains("Data version: 0.6.0-beta.1", tool.GetProperty("description").GetString(), StringComparison.Ordinal);
            var schema = tool.GetProperty("inputSchema");
            Assert.Equal("object", schema.GetProperty("type").GetString());
            Assert.Equal(JsonValueKind.Object, schema.GetProperty("properties").ValueKind);
            Assert.Equal(JsonValueKind.Array, schema.GetProperty("required").ValueKind);
            Assert.False(schema.GetProperty("additionalProperties").GetBoolean());
        }

        var scaffold = tools.Single(t => t.GetProperty("name").GetString() == "elsie_scaffold");
        var scaffoldSchema = scaffold.GetProperty("inputSchema");
        Assert.Equal("elsie", scaffoldSchema.GetProperty("properties").GetProperty("template").GetProperty("enum")[0].GetString());
        Assert.Equal("elsie-api", scaffoldSchema.GetProperty("properties").GetProperty("template").GetProperty("enum")[1].GetString());
    }

    [Fact]
    public void Print_config_contains_exact_elsie_mcp_entry()
    {
        using var document = JsonDocument.Parse(Program.ConfigText);
        var entry = document.RootElement.GetProperty("mcpServers").GetProperty("elsie");
        Assert.Equal("elsie-mcp", entry.GetProperty("command").GetString());
        Assert.Equal(JsonValueKind.Array, entry.GetProperty("args").ValueKind);
        Assert.EndsWith("\n", Program.ConfigText, StringComparison.Ordinal);
    }

    [Fact]
    public void Search_docs_returns_ranked_pages_with_snippets_and_respects_limit()
    {
        var server = CreateServer();
        var text = ToolText(Call(server, 1, "elsie_search_docs", new JsonObject { ["query"] = "antiforgery", ["limit"] = 3 }));
        Assert.Contains("docs/guide/forms-and-antiforgery.md", text, StringComparison.Ordinal);
        Assert.Contains("antiforgery", text, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Use elsie_get_doc", text, StringComparison.Ordinal);

        var limited = ToolText(Call(server, 2, "elsie_search_docs", new JsonObject { ["query"] = "el", ["limit"] = 1 }));
        Assert.Equal(1, CountEntries(limited));
    }

    private static int CountEntries(string text)
    {
        var count = 0;
        for (var i = 1; i <= 20; i++)
        {
            if (text.Contains($"{i}. **", StringComparison.Ordinal))
            {
                count++;
            }
        }

        return count;
    }

    [Fact]
    public void Search_docs_validates_arguments()
    {
        var server = CreateServer();
        AssertInvalidParams(Call(server, 1, "elsie_search_docs", []));
        AssertInvalidParams(Call(server, 2, "elsie_search_docs", new JsonObject { ["query"] = "   " }));
        AssertInvalidParams(Call(server, 3, "elsie_search_docs", new JsonObject { ["query"] = "route", ["limit"] = 0 }));
        AssertInvalidParams(Call(server, 4, "elsie_search_docs", new JsonObject { ["query"] = "route", ["limit"] = 21 }));
        AssertInvalidParams(Call(server, 5, "elsie_search_docs", new JsonObject { ["query"] = "route", ["limit"] = "3" }));
        AssertInvalidParams(Call(server, 6, "elsie_search_docs", new JsonObject { ["query"] = "route", ["extra"] = true }));
        AssertInvalidParams(Call(server, 7, "elsie_search_docs", new JsonObject { ["query"] = 12 }));
    }

    [Fact]
    public void Get_doc_returns_markdown_and_reports_missing_paths()
    {
        var server = CreateServer();
        var text = ToolText(Call(server, 1, "elsie_get_doc", new JsonObject { ["path"] = "docs/guide/routing-and-handlers.md" }));
        Assert.Contains("# Routing and handlers", text, StringComparison.Ordinal);
        Assert.Contains("ElsieApp.Create", text, StringComparison.Ordinal);

        var alias = ToolText(Call(server, 2, "elsie_get_doc", new JsonObject { ["path"] = "guide/testing.md" }));
        Assert.Contains("# Testing", alias, StringComparison.Ordinal);

        var missing = Call(server, 3, "elsie_get_doc", new JsonObject { ["path"] = "docs/does-not-exist.md" });
        var error = ToolError(missing);
        Assert.Contains("not found", error["content"]![0]!["text"]!.GetValue<string>(), StringComparison.Ordinal);

        AssertInvalidParams(Call(server, 4, "elsie_get_doc", []));
        AssertInvalidParams(Call(server, 5, "elsie_get_doc", new JsonObject { ["path"] = "" }));
        AssertInvalidParams(Call(server, 6, "elsie_get_doc", new JsonObject { ["path"] = 42 }));
        AssertInvalidParams(Call(server, 7, "elsie_get_doc", new JsonObject { ["path"] = "docs/guide/routing-and-handlers.md", ["extra"] = "x" }));

        var traversal = Call(server, 8, "elsie_get_doc", new JsonObject { ["path"] = "../README.md" });
        ToolError(traversal);
    }

    [Fact]
    public void Search_api_finds_types_and_members()
    {
        var server = CreateServer();
        var typeSearch = ToolText(Call(server, 1, "elsie_search_api", new JsonObject { ["query"] = "ElsieApp" }));
        Assert.Contains("Elsie.Web.ElsieApp", typeSearch, StringComparison.Ordinal);
        Assert.Contains("Namespace", typeSearch, StringComparison.Ordinal);
        Assert.Contains("Signature", typeSearch, StringComparison.Ordinal);
        Assert.Contains("Summary", typeSearch, StringComparison.Ordinal);

        var memberSearch = ToolText(Call(server, 2, "elsie_search_api", new JsonObject { ["query"] = "MapGet" }));
        Assert.Contains("MapGet", memberSearch, StringComparison.Ordinal);
        Assert.Contains("ElsieEndpointRouteBuilderExtensions", memberSearch, StringComparison.Ordinal);

        var nothing = ToolText(Call(server, 3, "elsie_search_api", new JsonObject { ["query"] = "zzzzzznotarealtype" }));
        Assert.Contains("No Elsie API", nothing, StringComparison.Ordinal);
    }

    [Fact]
    public void Search_api_validates_arguments()
    {
        var server = CreateServer();
        AssertInvalidParams(Call(server, 1, "elsie_search_api", []));
        AssertInvalidParams(Call(server, 2, "elsie_search_api", new JsonObject { ["query"] = " " }));
        AssertInvalidParams(Call(server, 3, "elsie_search_api", new JsonObject { ["query"] = "ElsieApp", ["limit"] = 5 }));
        AssertInvalidParams(Call(server, 4, "elsie_search_api", new JsonObject { ["query"] = false }));
    }

    [Fact]
    public void Get_api_returns_signature_members_parameters_and_remarks()
    {
        var server = CreateServer();
        var app = ToolText(Call(server, 1, "elsie_get_api", new JsonObject { ["typeName"] = "Elsie.Web.ElsieApp" }));
        Assert.Contains("# Elsie.Web.ElsieApp", app, StringComparison.Ordinal);
        Assert.Contains("```csharp", app, StringComparison.Ordinal);
        Assert.Contains("## Members", app, StringComparison.Ordinal);
        Assert.Contains("Methods", app, StringComparison.Ordinal);
        Assert.Contains("public static ElsieApp Create(", app, StringComparison.Ordinal);

        var result = ToolText(Call(server, 2, "elsie_get_api", new JsonObject { ["typeName"] = "ElsieResult" }));
        Assert.Contains("# Elsie.ElsieResult", result, StringComparison.Ordinal);
        Assert.Contains("Parameters:", result, StringComparison.Ordinal);
        Assert.Contains("Summary", app, StringComparison.Ordinal);

        var missing = Call(server, 3, "elsie_get_api", new JsonObject { ["typeName"] = "Elsie.NotARealType" });
        var error = ToolError(missing);
        Assert.Contains("not found", error["content"]![0]!["text"]!.GetValue<string>(), StringComparison.Ordinal);

        AssertInvalidParams(Call(server, 4, "elsie_get_api", []));
        AssertInvalidParams(Call(server, 5, "elsie_get_api", new JsonObject { ["typeName"] = "" }));
        AssertInvalidParams(Call(server, 6, "elsie_get_api", new JsonObject { ["typeName"] = 5 }));
    }

    [Fact]
    public void Scaffold_shows_template_files_without_writing_to_disk()
    {
        var server = CreateServer();
        var text = ToolText(Call(server, 1, "elsie_scaffold", new JsonObject { ["template"] = "elsie", ["name"] = "HelloApp" }));
        Assert.Contains("# Scaffold: elsie (HelloApp)", text, StringComparison.Ordinal);
        Assert.Contains("Nothing was written to disk", text, StringComparison.Ordinal);
        Assert.Contains("## `HelloApp.csproj`", text, StringComparison.Ordinal);
        Assert.Contains("## `Program.cs`", text, StringComparison.Ordinal);
        Assert.Contains("<PackageReference Include=\"Elsie\"", text, StringComparison.Ordinal);
        Assert.Contains("ElsieWeb.Run<AppModule>", text, StringComparison.Ordinal);

        var api = ToolText(Call(server, 2, "elsie_scaffold", new JsonObject { ["template"] = "elsie-api", ["name"] = "TodosApi" }));
        Assert.Contains("## `TodosApi.csproj`", api, StringComparison.Ordinal);
        Assert.Contains("Elsie.Auth", api, StringComparison.Ordinal);
        Assert.Contains("ElsieApi", api, StringComparison.Ordinal);

        AssertInvalidParams(Call(server, 3, "elsie_scaffold", new JsonObject { ["template"] = "other", ["name"] = "App" }));
        AssertInvalidParams(Call(server, 4, "elsie_scaffold", new JsonObject { ["template"] = "elsie" }));
        AssertInvalidParams(Call(server, 5, "elsie_scaffold", new JsonObject { ["template"] = "elsie", ["name"] = "../Bad" }));
        AssertInvalidParams(Call(server, 6, "elsie_scaffold", new JsonObject { ["template"] = "elsie", ["name"] = "1Bad" }));
        AssertInvalidParams(Call(server, 7, "elsie_scaffold", new JsonObject { ["template"] = "elsie", ["name"] = "App", ["write"] = true }));
    }

    [Fact]
    public void Route_examples_returns_canonical_sections_from_docs()
    {
        var server = CreateServer();
        var text = ToolText(Call(server, 1, "elsie_route_examples", []));
        foreach (var heading in new[] { "## Handler", "## Middleware", "## View", "## Form", "## Session", "## Data", "## Background job" })
        {
            Assert.Contains(heading, text, StringComparison.Ordinal);
        }

        Assert.Contains("```csharp", text, StringComparison.Ordinal);
        Assert.Contains("ElsieApp.Create", text, StringComparison.Ordinal);
        Assert.Contains("AddElsieViews", text, StringComparison.Ordinal);
        Assert.Contains("BindFormAsync", text, StringComparison.Ordinal);
        Assert.Contains("AddElsieSession", text, StringComparison.Ordinal);
        Assert.Contains("AddElsieDataSqlite", text, StringComparison.Ordinal);
        Assert.Contains("BackgroundJobs", text, StringComparison.Ordinal);
        Assert.Contains("Data version: 0.6.0-beta.1", text, StringComparison.Ordinal);

        AssertInvalidParams(Call(server, 2, "elsie_route_examples", new JsonObject { ["extra"] = 1 }));
    }
}
