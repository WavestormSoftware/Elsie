using System.Text.Json.Nodes;

namespace Elsie.Mcp;

internal sealed record ToolDefinition(string Name, string Description, JsonObject InputSchema);

internal static class ToolCatalog
{
    public static IReadOnlyList<ToolDefinition> BuildTools(string dataVersionNote)
    {
        return
        [
            new ToolDefinition(
                "elsie_search_docs",
                "Search the bundled Elsie guide and reference docs. Returns the best matching pages with paths and snippets. " + dataVersionNote,
                new JsonObject
                {
                    ["type"] = "object",
                    ["properties"] = new JsonObject
                    {
                        ["query"] = new JsonObject
                        {
                            ["type"] = "string",
                            ["minLength"] = 1,
                            ["description"] = "Words or a phrase to search for, for example 'antiforgery', 'sessions', or 'SQLite migrations'.",
                        },
                        ["limit"] = new JsonObject
                        {
                            ["type"] = "integer",
                            ["minimum"] = 1,
                            ["maximum"] = 20,
                            ["default"] = 5,
                            ["description"] = "Maximum number of pages to return (1-20, default 5).",
                        },
                    },
                    ["required"] = new JsonArray("query"),
                    ["additionalProperties"] = false,
                }),
            new ToolDefinition(
                "elsie_get_doc",
                "Return one bundled Elsie documentation page as Markdown. Use a path from elsie_search_docs, such as docs/guide/routing-and-handlers.md. " + dataVersionNote,
                new JsonObject
                {
                    ["type"] = "object",
                    ["properties"] = new JsonObject
                    {
                        ["path"] = new JsonObject
                        {
                            ["type"] = "string",
                            ["minLength"] = 1,
                            ["description"] = "Documentation path, for example docs/guide/routing-and-handlers.md, docs/mcp.md, or guide/security.md.",
                        },
                    },
                    ["required"] = new JsonArray("path"),
                    ["additionalProperties"] = false,
                }),
            new ToolDefinition(
                "elsie_search_api",
                "Find Elsie public API types and members by name. Returns namespace, signature, and XML summary for each match. " + dataVersionNote,
                new JsonObject
                {
                    ["type"] = "object",
                    ["properties"] = new JsonObject
                    {
                        ["query"] = new JsonObject
                        {
                            ["type"] = "string",
                            ["minLength"] = 1,
                            ["description"] = "Type or member name, for example ElsieApp, ElsieModule, MapGet, or FromQuery.",
                        },
                    },
                    ["required"] = new JsonArray("query"),
                    ["additionalProperties"] = false,
                }),
            new ToolDefinition(
                "elsie_get_api",
                "Return the full signature, members, parameters, and remarks for one Elsie public type. " + dataVersionNote,
                new JsonObject
                {
                    ["type"] = "object",
                    ["properties"] = new JsonObject
                    {
                        ["typeName"] = new JsonObject
                        {
                            ["type"] = "string",
                            ["minLength"] = 1,
                            ["description"] = "Full or short type name, for example Elsie.Web.ElsieApp, ElsieModule, or ElsieResult.",
                        },
                    },
                    ["required"] = new JsonArray("typeName"),
                    ["additionalProperties"] = false,
                }),
            new ToolDefinition(
                "elsie_scaffold",
                "Show the files and exact content of an Elsie starter template so you can create them without running a process. This tool never writes to disk. " + dataVersionNote,
                new JsonObject
                {
                    ["type"] = "object",
                    ["properties"] = new JsonObject
                    {
                        ["template"] = new JsonObject
                        {
                            ["type"] = "string",
                            ["enum"] = new JsonArray("elsie", "elsie-api"),
                            ["description"] = "Template name: 'elsie' (minimal) or 'elsie-api' (CRUD API with auth and OpenAPI).",
                        },
                        ["name"] = new JsonObject
                        {
                            ["type"] = "string",
                            ["minLength"] = 1,
                            ["maxLength"] = 100,
                            ["pattern"] = "^[A-Za-z_][A-Za-z0-9_]*$",
                            ["description"] = "App/project name, used to rename the .csproj file.",
                        },
                    },
                    ["required"] = new JsonArray("template", "name"),
                    ["additionalProperties"] = false,
                }),
            new ToolDefinition(
                "elsie_route_examples",
                "Return canonical Elsie examples for handlers, middleware, views, forms, sessions, data, and background jobs as Markdown extracted from the bundled guide. " + dataVersionNote,
                new JsonObject
                {
                    ["type"] = "object",
                    ["properties"] = new JsonObject(),
                    ["required"] = new JsonArray(),
                    ["additionalProperties"] = false,
                }),
        ];
    }
}
