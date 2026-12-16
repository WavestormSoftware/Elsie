# MCP server and coding-agent setup

Elsie ships a Model Context Protocol (MCP) server, `elsie-mcp`, so coding agents can search the Elsie docs and API and get exact templates and route examples **offline**, without a repository checkout.

The server is a .NET tool/NuGet package (`Elsie.Mcp`) that speaks MCP over stdio. It has no third-party dependencies and makes no network calls at runtime. Its docs, templates, and compact API data (generated from the built assemblies and XML docs) are embedded in the package.

## Install

```bash
dotnet tool install -g Elsie.Mcp
elsie-mcp --version
elsie-mcp --help
```

## Add it to your agent

Print the exact JSON configuration:

```bash
elsie-mcp --print-config
```

That prints:

```json
{
  "mcpServers": {
    "elsie": {
      "command": "elsie-mcp",
      "args": []
    }
  }
}
```

- **Claude Code:** paste the JSON above into your MCP configuration (or your project `.mcp.json`), or run `claude mcp add elsie -- elsie-mcp`.
- **Claude Desktop:** add the same `"elsie"` entry under `"mcpServers"` in `claude_desktop_config.json`.
- **Codex:** add the equivalent server to `~/.codex/config.toml`:

  ```toml
  [mcp_servers.elsie]
  command = "elsie-mcp"
  args = []
  ```

  Or run `codex mcp add elsie -- elsie-mcp`.

Restart the agent after changing its MCP configuration. `elsie-mcp` must be on the `PATH` that the agent sees (for a global .NET tool, usually `~/.dotnet/tools`).

## Tools

| Tool | What it returns |
|---|---|
| `elsie_search_docs(query, limit)` | Best matching guide/reference pages with source path, title, and a snippet (`limit` 1–20, default 5). |
| `elsie_get_doc(path)` | One bundled docs page as Markdown (for example `docs/guide/routing-and-handlers.md`). |
| `elsie_search_api(query)` | Public Elsie types and members matching a name, with namespace, signature, and XML summary. |
| `elsie_get_api(typeName)` | Full type signature, members, parameters, returns, exceptions, and remarks for one type. |
| `elsie_scaffold(template, name)` | Shows the exact files and content of the `elsie` or `elsie-api` template for a chosen app name. It never writes to disk. |
| `elsie_route_examples()` | Canonical handler, middleware, view, form, session, data, and background-job examples extracted from the bundled guide docs. |

Each tool description includes the bundled data version and states that the data was built from `docs/` and the Release assemblies. To refresh the embedded data, rebuild the repository (the `Elsie.Mcp` build target runs `tools/Elsie.DocsGen --mcp-data`).

## Hosted agents that only accept a skill file

Some cloud agents accept only a skill file or folder and cannot launch a local stdio process. Use the self-contained skill instead:

- Copy or point the agent at [`skills/elsie/SKILL.md`](../skills/elsie/SKILL.md), with the `references/` folder and `checklist.md` beside it.
- In a local checkout, run `elsie skill` to copy the folder to `./.claude/skills/elsie`, or `elsie skill --output <folder>` / `elsie skill --force` to choose or overwrite the target.
- The skill contains the canonical snippets inline, so an agent with only that folder can write correct Elsie code without fetching docs or starting an MCP server.

If the agent can read a single text file instead, give it `llms.txt` (short index) or `llms-full.txt` (the whole documentation plus a one-line API index).

## Security and limits

`elsie-mcp` only reads embedded data and writes JSON-RPC responses to stdout. It does not open sockets, make HTTP requests, read project files, or write files. Tool input is validated against each tool's JSON schema; protocol errors use JSON-RPC error codes and tool execution errors use an `isError: true` result.
