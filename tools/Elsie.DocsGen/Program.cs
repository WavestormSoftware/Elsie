using Elsie.DocsGen;

var repoRoot = SiteBuilder.FindRepositoryRoot(Directory.GetCurrentDirectory());
var outputDirectory = "site";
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
        Console.WriteLine("Usage: Elsie.DocsGen [--output <dir>] [--root <repo>] [--assemblies <a.dll;b.dll>]");
        Console.WriteLine("Builds the static documentation site from docs/ and the Release built assemblies.");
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
    var result = SiteBuilder.Build(repoRoot, outputDirectory, assemblyPaths);
    Console.WriteLine($"Generated {result.PageCount} HTML pages in {result.OutputDirectory} ({result.GuidePageCount} guide, {result.DocsPageCount} reference docs, {result.ApiPageCount} API including {result.NamespacePageCount} namespace pages).");
    Console.WriteLine($"Search index: {result.SearchIndex.Count} public types.");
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
