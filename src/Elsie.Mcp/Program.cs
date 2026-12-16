using System.Reflection;

namespace Elsie.Mcp;

internal static class Program
{
    internal static string ConfigText => ConfigJson.Replace("\r\n", "\n", StringComparison.Ordinal) + "\n";

    private const string ConfigJson =
        """
        {
          "mcpServers": {
            "elsie": {
              "command": "elsie-mcp",
              "args": []
            }
          }
        }
        """;

    public static int Main(string[] args)
    {
        if (args.Length > 0)
        {
            switch (args[0])
            {
                case "--print-config":
                    Console.Out.Write(ConfigText);
                    return 0;
                case "--help" or "-h" or "-?":
                    Console.WriteLine("Usage: elsie-mcp [--print-config] [--version] [--help]");
                    Console.WriteLine();
                    Console.WriteLine("Elsie MCP server over stdio. With no options, reads newline-delimited JSON-RPC 2.0");
                    Console.WriteLine("messages on stdin and writes responses on stdout. All docs and API data are embedded;");
                    Console.WriteLine("no network access and no repository checkout are required.");
                    Console.WriteLine();
                    Console.WriteLine("Options:");
                    Console.WriteLine("  --print-config   Print the MCP server JSON configuration for Claude Code / Claude Desktop / Codex.");
                    Console.WriteLine("  --version        Print the Elsie.Mcp package version.");
                    Console.WriteLine("  --help           Show this help.");
                    return 0;
                case "--version" or "-v":
                    Console.WriteLine(GetVersion());
                    return 0;
                default:
                    Console.Error.WriteLine($"Error: unknown option '{args[0]}'. Run 'elsie-mcp --help'.");
                    return 1;
            }
        }

        AgentData data;
        try
        {
            data = AgentData.Load();
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or System.Text.Json.JsonException)
        {
            Console.Error.WriteLine("Error: could not load embedded Elsie MCP data: " + ex.Message);
            return 1;
        }

        var server = new McpServer(data);
        while (Console.In.ReadLine() is { } line)
        {
            if (string.IsNullOrWhiteSpace(line))
            {
                continue;
            }

            var response = server.HandleLine(line);
            if (response is not null)
            {
                Console.Out.WriteLine(response);
                Console.Out.Flush();
            }
        }

        return 0;
    }

    private static string GetVersion()
    {
        var informational = typeof(Program).Assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        if (!string.IsNullOrWhiteSpace(informational))
        {
            var plus = informational.IndexOf('+', StringComparison.Ordinal);
            return plus > 0 ? informational[..plus] : informational;
        }

        return typeof(Program).Assembly.GetName().Version?.ToString() ?? "0.0.0";
    }
}
