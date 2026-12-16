using System.Text;
using Elsie.DocsGen;

var repoRoot = SiteBuilder.FindRepositoryRoot(Directory.GetCurrentDirectory());
var outputDirectory = "site";
var configuration = "Release";
string? mcpDataPath = null;
List<string>? assemblyPaths = null;

for (var i = 0; i < args.Length; i++)
{
    var arg = args[i];
    if (arg is "--output" or "-o")
    {
        if (i + 1 >= args.Length)
        {
            Console.Error.WriteLine("error: --output requires a directory path");
            return 1;
        }

        outputDirectory = args[++i];
    }
    else if (arg is "--root")
    {
        if (i + 1 >= args.Length)
        {
            Console.Error.WriteLine("error: --root requires a repository directory");
            return 1;
        }

        repoRoot = SiteBuilder.FindRepositoryRoot(args[++i]);
    }
    else if (arg is "--configuration" or "-c")
    {
        if (i + 1 >= args.Length)
        {
            Console.Error.WriteLine("error: --configuration requires a build configuration");
            return 1;
        }

        configuration = args[++i];
    }
    else if (arg is "--mcp-data")
    {
        if (i + 1 >= args.Length)
        {
            Console.Error.WriteLine("error: --mcp-data requires an output file path");
            return 1;
        }

        mcpDataPath = args[++i];
    }
    else if (arg is "--assemblies")
    {
        if (i + 1 >= args.Length)
        {
            Console.Error.WriteLine("error: --assemblies requires assembly paths separated by ';'");
            return 1;
        }

        assemblyPaths = args[++i].Split(';', StringSplitOptions.RemoveEmptyEntries).Select(Path.GetFullPath).ToList();
    }
    else if (arg is "--help" or "-h")
    {
        Console.WriteLine("Usage: Elsie.DocsGen [--output <dir>] [--root <repo>] [--configuration <config>] [--assemblies <a.dll;b.dll>] [--mcp-data <file>]");
        Console.WriteLine("Builds the static documentation site from docs/ and the built assemblies, including llms.txt and llms-full.txt.");
        Console.WriteLine("With --mcp-data, writes the compact API data embedded in the Elsie MCP server package.");
        return 0;
    }
    else if (!arg.StartsWith('-'))
    {
        outputDirectory = arg;
    }
    else
    {
        Console.Error.WriteLine($"error: unknown option {arg}");
        return 1;
    }
}

try
{
    if (mcpDataPath is not null)
    {
        var assemblies = assemblyPaths is { Count: > 0 }
            ? assemblyPaths
            : ApiModel.DiscoverAssemblies(repoRoot, configuration);
        if (assemblies.Count == 0)
        {
            Console.Error.WriteLine($"error: no built Elsie assemblies with XML documentation were found for configuration '{configuration}'. Build the solution first.");
            return 1;
        }

        var api = ApiModel.Build(assemblies, ApiModel.DiscoverProbeDirectories(repoRoot, configuration));
        if (api.MissingDocs.Count > 0)
        {
            Console.Error.WriteLine($"Missing XML documentation for {api.MissingDocs.Count} public member(s):");
            foreach (var missing in api.MissingDocs)
            {
                Console.Error.WriteLine("  " + missing);
            }

            return 1;
        }

        var data = McpDataBuilder.Build(api, LlmsBuilder.ReadVersion(repoRoot));
        var fullPath = Path.GetFullPath(mcpDataPath);
        var parent = Path.GetDirectoryName(fullPath);
        if (!string.IsNullOrEmpty(parent))
        {
            Directory.CreateDirectory(parent);
        }

        File.WriteAllText(fullPath, McpDataBuilder.Serialize(data), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        Console.WriteLine($"Generated MCP API data for {api.Types.Count} types in {fullPath} (Elsie {data.Version}).");
        return 0;
    }

    var result = SiteBuilder.Build(repoRoot, outputDirectory, assemblyPaths, configuration);
    Console.WriteLine($"Generated {result.PageCount} HTML pages in {result.OutputDirectory} ({result.GuidePageCount} guide, {result.DocsPageCount} reference docs, {result.ApiPageCount} API including {result.NamespacePageCount} namespace pages).");
    Console.WriteLine($"Search index: {result.SearchIndex.Count} public types. Wrote llms.txt and llms-full.txt to the site root and repository root.");
    var failed = false;
    if (result.MissingDocs.Count > 0)
    {
        failed = true;
        Console.Error.WriteLine($"Missing XML documentation for {result.MissingDocs.Count} public member(s):");
        foreach (var missing in result.MissingDocs)
        {
            Console.Error.WriteLine("  " + missing);
        }
    }

    if (result.BrokenLinks.Count > 0)
    {
        failed = true;
        Console.Error.WriteLine($"Found {result.BrokenLinks.Count} broken internal link(s):");
        foreach (var broken in result.BrokenLinks)
        {
            Console.Error.WriteLine("  " + broken);
        }
    }

    if (failed)
    {
        Console.Error.WriteLine("Documentation build failed.");
        return 1;
    }

    Console.WriteLine("Documentation build passed (0 missing API docs, 0 broken internal links).");
    return 0;
}
catch (Exception ex)
{
    Console.Error.WriteLine("error: " + ex.Message);
    return 1;
}
