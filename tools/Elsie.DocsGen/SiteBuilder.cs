using System.Text;
using System.Text.Json;

namespace Elsie.DocsGen;

public sealed class SiteBuildResult
{
    public required int PageCount { get; init; }
    public required int GuidePageCount { get; init; }
    public required int DocsPageCount { get; init; }
    public required int ApiPageCount { get; init; }
    public required int NamespacePageCount { get; init; }
    public required string OutputDirectory { get; init; }
    public required IReadOnlyList<string> BrokenLinks { get; init; }
    public required IReadOnlyList<string> MissingDocs { get; init; }
    public required IReadOnlyList<SearchIndexEntry> SearchIndex { get; init; }
    public required IReadOnlyList<string> GeneratedPages { get; init; }
}

/// <summary>Builds the static Elsie documentation site from Markdown sources and built assemblies.</summary>
public static class SiteBuilder
{
    private static readonly (string File, string FallbackTitle)[] GuideOrder =
    [
        ("index.md", "Elsie guide"),
        ("getting-started.md", "Getting started"),
        ("routing-and-handlers.md", "Routing and handlers"),
        ("views-and-templates.md", "Views and templates"),
        ("static-files.md", "Static files"),
        ("json-and-problem-details.md", "JSON APIs and Problem Details"),
        ("forms-and-antiforgery.md", "Forms and antiforgery"),
        ("sessions-and-flash.md", "Sessions and flash"),
        ("security.md", "Security basics"),
        ("data-and-migrations.md", "Data and migrations"),
        ("caching.md", "Caching"),
        ("background-jobs.md", "Background jobs"),
        ("realtime.md", "Realtime"),
        ("testing.md", "Testing"),
        ("deploy-to-production.md", "Deploy to production"),
    ];

    private static readonly JsonSerializerOptions SearchJsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        NewLine = "\n",
    };

    public static string FindRepositoryRoot(string startDirectory)
    {
        var current = Path.GetFullPath(startDirectory);
        while (!string.IsNullOrEmpty(current))
        {
            if (File.Exists(Path.Combine(current, "Elsie.sln")))
            {
                return current;
            }

            var parent = Directory.GetParent(current);
            if (parent is null)
            {
                break;
            }

            current = parent.FullName;
        }

        return Path.GetFullPath(startDirectory);
    }

    public static SiteBuildResult Build(
        string repositoryRoot,
        string outputDirectory,
        IReadOnlyList<string>? assemblyPaths = null,
        string configuration = "Release")
    {
        var rootFull = Path.GetFullPath(repositoryRoot);
        var docsRoot = Path.Combine(rootFull, "docs");
        if (!Directory.Exists(docsRoot))
        {
            throw new DirectoryNotFoundException($"Documentation folder not found: {docsRoot}");
        }

        var assemblies = assemblyPaths is { Count: > 0 }
            ? assemblyPaths
            : ApiModel.DiscoverAssemblies(rootFull, configuration);
        if (assemblies.Count == 0)
        {
            throw new InvalidOperationException("No built Elsie assemblies with XML documentation were found. Run 'dotnet build Elsie.sln -c Release --no-restore' first.");
        }

        var api = ApiModel.Build(assemblies, ApiModel.DiscoverProbeDirectories(rootFull, configuration));
        var searchEntries = SearchIndexBuilder.Build(api);
        var searchJson = JsonSerializer.Serialize(searchEntries, SearchJsonOptions).Replace("\r\n", "\n", StringComparison.Ordinal);

        var pageMap = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["README.md"] = "index.html",
        };

        var guidePages = new List<PageInfo>();
        var docsPages = new List<PageInfo>();
        var guideDir = Path.Combine(docsRoot, "guide");
        if (Directory.Exists(guideDir))
        {
            foreach (var (file, fallbackTitle) in GuideOrder)
            {
                var fullPath = Path.Combine(guideDir, file);
                if (!File.Exists(fullPath))
                {
                    continue;
                }

                var outputPath = file == "index.md" ? "guide/index.html" : "guide/" + Path.GetFileNameWithoutExtension(file) + ".html";
                var sourceRepoPath = "docs/guide/" + file;
                pageMap[sourceRepoPath] = outputPath;
                var markdown = File.ReadAllText(fullPath);
                guidePages.Add(new PageInfo
                {
                    Title = MarkdownRenderer.ExtractTitle(markdown, fallbackTitle),
                    OutputPath = outputPath,
                    SourcePath = sourceRepoPath,
                    Description = MarkdownRenderer.ExtractDescription(markdown),
                    Section = "guide",
                    Markdown = markdown,
                    ShowSidebar = true,
                    SourceAbsolutePath = fullPath,
                });
            }
        }

        var knownGuidePaths = pageMap.Keys.ToHashSet(StringComparer.Ordinal);
        foreach (var fullPath in Directory.EnumerateFiles(docsRoot, "*.md", SearchOption.TopDirectoryOnly)
                     .OrderBy(path => Path.GetFileName(path), StringComparer.Ordinal))
        {
            var fileName = Path.GetFileName(fullPath);
            if (fileName.Equals("PLAN.md", StringComparison.OrdinalIgnoreCase) || fileName.Equals("ARCHITECTURE.md", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var outputPath = "docs/" + Path.GetFileNameWithoutExtension(fileName) + ".html";
            var sourceRepoPath = "docs/" + fileName;
            pageMap[sourceRepoPath] = outputPath;
            var markdown = File.ReadAllText(fullPath);
            docsPages.Add(new PageInfo
            {
                Title = MarkdownRenderer.ExtractTitle(markdown, HumanizeFile(fileName)),
                OutputPath = outputPath,
                SourcePath = sourceRepoPath,
                Description = MarkdownRenderer.ExtractDescription(markdown),
                Section = "docs",
                Markdown = markdown,
                ShowSidebar = true,
                SourceAbsolutePath = fullPath,
            });
        }

        var pages = new List<PageInfo>();
        pages.Add(BuildLandingPage(guidePages, docsPages, pageMap, rootFull, searchEntries, api));

        foreach (var page in guidePages.Concat(docsPages))
        {
            var renderer = new MarkdownRenderer(link => LinkRewriter.Rewrite(link, page.SourcePath!, page.OutputPath, pageMap, rootFull));
            page.Body = renderer.Render(page.Markdown!);
            pages.Add(page);
        }

        var apiPages = new List<PageInfo>();
        var apiIndex = BuildApiIndexPage(api, searchEntries);
        apiPages.Add(apiIndex);
        pages.Add(apiIndex);

        foreach (var apiNamespace in api.Namespaces)
        {
            var body = ApiRenderer.RenderNamespacePage(api, apiNamespace, apiNamespace.PagePath);
            var page = new PageInfo
            {
                Title = "Namespace " + (string.IsNullOrEmpty(apiNamespace.Name) ? "global" : apiNamespace.Name),
                OutputPath = apiNamespace.PagePath,
                Section = "api",
                Description = $"Public API types in the {apiNamespace.Name} namespace.",
                Body = body,
                ShowSidebar = true,
                ActiveNamespace = apiNamespace.Name,
            };
            apiPages.Add(page);
            pages.Add(page);
        }

        foreach (var apiType in api.Types)
        {
            var body = ApiRenderer.RenderTypePage(api, apiType, apiType.PagePath);
            var page = new PageInfo
            {
                Title = apiType.DisplayName + " API reference",
                OutputPath = apiType.PagePath,
                Section = "api",
                Description = apiType.Doc?.PlainTextSummary ?? $"API reference for {apiType.FullName}.",
                Body = body,
                ShowSidebar = true,
                ActiveNamespace = apiType.Namespace,
            };
            apiPages.Add(page);
            pages.Add(page);
        }

        var outputFull = Path.GetFullPath(outputDirectory);
        if (outputFull == rootFull || string.Equals(outputFull, Path.GetPathRoot(outputFull), StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("Refusing to use the repository root or a filesystem root as the site output directory.");
        }

        if (Directory.Exists(outputFull))
        {
            Directory.Delete(outputFull, true);
        }

        var version = LlmsBuilder.ReadVersion(rootFull);
        var llmsGuide = guidePages
            .Select(page => new LlmsPage(page.Title, page.OutputPath, page.SourcePath!, page.Description, page.Markdown!))
            .ToList();
        var llmsDocs = docsPages
            .Select(page => new LlmsPage(page.Title, page.OutputPath, page.SourcePath!, page.Description, page.Markdown!))
            .ToList();
        var llmsShort = LlmsBuilder.BuildShort(llmsGuide, llmsDocs, api, version);
        var llmsFull = LlmsBuilder.BuildFull(llmsGuide, llmsDocs, api, version);

        Directory.CreateDirectory(outputFull);
        Directory.CreateDirectory(Path.Combine(outputFull, "assets"));
        WriteText(Path.Combine(outputFull, "assets", "site.css"), SiteAssets.Css);
        WriteText(Path.Combine(outputFull, "search-index.json"), searchJson + "\n");
        WriteText(Path.Combine(outputFull, "llms.txt"), llmsShort);
        WriteText(Path.Combine(outputFull, "llms-full.txt"), llmsFull);
        if (!string.Equals(outputFull, rootFull, StringComparison.OrdinalIgnoreCase))
        {
            WriteText(Path.Combine(rootFull, "llms.txt"), llmsShort);
            WriteText(Path.Combine(rootFull, "llms-full.txt"), llmsFull);
        }

        // The API index has no inline search data because it filters its server-rendered list.
        var inlineSearchJson = EscapeJsonForHtml(searchJson);
        foreach (var page in pages)
        {
            var needsSearchData = page.OutputPath == "index.html";
            var html = RenderLayout(page, guidePages, docsPages, api, needsSearchData ? inlineSearchJson : null, rootFull);
            var targetPath = Path.Combine(outputFull, page.OutputPath.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(targetPath)!);
            WriteText(targetPath, html);
        }

        var brokenLinks = SiteLinkChecker.FindBrokenLinks(outputFull);
        var generated = pages.Select(page => page.OutputPath).OrderBy(path => path, StringComparer.Ordinal).ToList();

        return new SiteBuildResult
        {
            PageCount = pages.Count,
            GuidePageCount = guidePages.Count,
            DocsPageCount = docsPages.Count,
            ApiPageCount = apiPages.Count,
            NamespacePageCount = api.Namespaces.Count,
            OutputDirectory = outputFull,
            BrokenLinks = brokenLinks,
            MissingDocs = api.MissingDocs,
            SearchIndex = searchEntries,
            GeneratedPages = generated,
        };
    }

    private static PageInfo BuildLandingPage(
        List<PageInfo> guidePages,
        List<PageInfo> docsPages,
        Dictionary<string, string> pageMap,
        string repositoryRoot,
        IReadOnlyList<SearchIndexEntry> searchEntries,
        ApiModel api)
    {
        var builder = new StringBuilder();
        builder.Append("<section class=\"hero\">\n");
        builder.Append("<p class=\"eyebrow\">.NET 10 · HTTP module framework</p>\n");
        builder.Append("<h1>Elsie</h1>\n");
        builder.Append("<p class=\"tagline\">A small HTTP module framework for .NET 10. Define routes in modules, return results, and run on Elsie's own lightweight host — no ASP.NET.</p>\n");
        builder.Append("<div class=\"hero-actions\"><a class=\"button\" href=\"guide/getting-started.html\">Start the guide</a><a class=\"button secondary\" href=\"api/index.html\">Browse the API</a><a class=\"button secondary\" href=\"https://github.com/WavestormSoftware/Elsie\">View on GitHub</a></div>\n");
        builder.Append("</section>\n");

        builder.Append("<section class=\"quickstart\">\n<h2>Start in one command</h2>\n");
        builder.Append("<p>After installing the .NET 10 SDK, install the CLI and scaffold a running app in one line:</p>\n");
        builder.Append(RenderCodeBlock("bash", "dotnet tool install -g Elsie.Cli && elsie new HelloApp && cd HelloApp && dotnet run"));
        builder.Append("<p>Or add the host package to an existing project:</p>\n");
        builder.Append(RenderCodeBlock("bash", "dotnet add package Elsie"));
        builder.Append(RenderCodeBlock("csharp", "using Elsie;\nusing Elsie.Web;\n\nElsieApp.Run<App>(args);\n\npublic sealed class App : ElsieModule\n{\n    public App()\n    {\n        Get(\"/\", () => \"Hello, Elsie!\");\n        Get(\"/hello/{name}\", (string name) => $\"Hello {name}!\");\n    }\n}"));
        builder.Append("</section>\n");

        builder.Append("<section>\n<h2>Explore the documentation</h2>\n<div class=\"card-grid\">\n");
        builder.Append("<a class=\"card\" href=\"guide/index.html\"><span class=\"card-kicker\">Guide</span><h3>Zero to deployed</h3><p>A linear, runnable tutorial from your first route through views, data, auth, caching, realtime, testing, and production.</p></a>\n");
        builder.Append("<a class=\"card\" href=\"docs/getting-started.html\"><span class=\"card-kicker\">Reference</span><h3>Reference docs</h3><p>Deep dives into routing, middleware, auth, hosting, HTTP/3, gRPC, observability, and the production checklist.</p></a>\n");
        builder.Append("<a class=\"card\" href=\"api/index.html\"><span class=\"card-kicker\">API</span><h3>API reference</h3><p>Generated from the public API and its XML documentation comments, with signatures, parameters, returns, and exceptions.</p></a>\n");
        builder.Append("<a class=\"card\" href=\"docs/cli.html\"><span class=\"card-kicker\">CLI</span><h3><code>elsie</code> commands</h3><p>Scaffold apps with <code>elsie new</code>, develop with <code>elsie dev</code>, and inspect declared routes with <code>elsie routes</code>.</p></a>\n");
        builder.Append("</div>\n</section>\n");

        builder.Append("<section>\n<h2>Search the type index</h2>\n");
        builder.Append("<div class=\"search-widget\" data-type-search data-mode=\"dynamic\" data-root=\"\">\n<label for=\"type-search\">Search API types</label>\n<input id=\"type-search\" class=\"search-input\" type=\"search\" placeholder=\"ElsieApp, options, sessions, cookies…\" autocomplete=\"off\">\n<p class=\"search-meta\" aria-live=\"polite\">");
        builder.Append(searchEntries.Count).Append(" types indexed. Search by name, namespace, or keyword.</p>\n<ul class=\"search-results\"></ul>\n</div>\n</section>\n");

        builder.Append("<section>\n<h2>Why Elsie</h2>\n<ul class=\"feature-list\">\n");
        builder.Append("<li><strong>Small modules, clear flow.</strong> Handlers live in singleton <code>ElsieModule</code> classes or minimal-API style groups, with one ordered middleware pipeline and one result model.</li>\n");
        builder.Append("<li><strong>Its own host.</strong> HTTP/1.1, HTTP/2, HTTP/3 (QUIC), WebSockets, SSE, gRPC, TLS, compression, static files, and OpenAPI run on Elsie's custom server with no ASP.NET dependency.</li>\n");
        builder.Append("<li><strong>Batteries as packages.</strong> Add <code>Elsie.Auth</code> for cookies, JWT, passwords, and antiforgery; <code>Elsie.Views</code> for Fluid/Liquid templates; <code>Elsie.Data</code> for plain ADO.NET helpers and migrations; <code>Elsie.Testing</code> for in-memory and loopback tests.</li>\n");
        builder.Append("<li><strong>Production minded.</strong> Secure defaults, startup key validation, rate limiting, request deadlines, caching, health checks, metrics, structured logs, and a deployment checklist.</li>\n");
        builder.Append("</ul>\n</section>\n");

        builder.Append("<section>\n<h2>Guide at a glance</h2>\n<ol>\n");
        foreach (var page in guidePages.Where(page => page.OutputPath != "guide/index.html"))
        {
            var href = LinkRewriter.RelativeUrl("index.html", page.OutputPath);
            builder.Append("<li><a href=\"").Append(MarkdownRenderer.EscapeHtml(href)).Append("\">").Append(MarkdownRenderer.EscapeHtml(page.Title)).Append("</a>");
            if (!string.IsNullOrEmpty(page.Description))
            {
                builder.Append(" — ").Append(MarkdownRenderer.EscapeHtml(page.Description));
            }

            builder.Append("</li>\n");
        }

        builder.Append("</ol>\n</section>\n");

        return new PageInfo
        {
            Title = "Elsie — HTTP module framework for .NET 10",
            OutputPath = "index.html",
            Section = "home",
            Description = "Elsie is a small Sinatra-style HTTP module framework for .NET 10 with its own lightweight host.",
            Body = builder.ToString(),
            ShowSidebar = false,
        };
    }

    private static PageInfo BuildApiIndexPage(ApiModel api, IReadOnlyList<SearchIndexEntry> searchEntries)
    {
        var builder = new StringBuilder();
        builder.Append("<header class=\"page-head\"><p class=\"eyebrow\">API reference</p><h1>Public API</h1>");
        builder.Append("<p class=\"lede\">").Append(api.Types.Count).Append(api.Types.Count == 1 ? " public type" : " public types");
        builder.Append(" across ").Append(api.Namespaces.Count).Append(api.Namespaces.Count == 1 ? " namespace." : " namespaces.").Append(" Generated from the built assemblies and their XML documentation comments.</p></header>\n");
        builder.Append("<div class=\"search-widget\" data-type-search data-mode=\"filter\" data-root=\"../\">\n");
        builder.Append("<label for=\"type-search\">Filter the type index</label>\n");
        builder.Append("<input id=\"type-search\" class=\"search-input\" type=\"search\" placeholder=\"Filter by type name, namespace, or keyword…\" autocomplete=\"off\">\n");
        builder.Append("<p class=\"search-meta\" aria-live=\"polite\">").Append(searchEntries.Count).Append(" types indexed.</p>\n");
        builder.Append("</div>\n");
        builder.Append("<div id=\"type-index\">\n");
        builder.Append(ApiRenderer.RenderTypeIndexList(api, "api/index.html"));
        builder.Append("</div>\n");
        return new PageInfo
        {
            Title = "API reference",
            OutputPath = "api/index.html",
            Section = "api",
            Description = "Generated reference for the Elsie public API.",
            Body = builder.ToString(),
            ShowSidebar = true,
        };
    }

    private static string RenderCodeBlock(string language, string code)
    {
        var escaped = MarkdownRenderer.EscapeHtml(code);
        return $"<div class=\"code-block\" data-lang=\"{MarkdownRenderer.EscapeHtml(language)}\">\n  <div class=\"code-head\"><span class=\"code-lang\">{MarkdownRenderer.EscapeHtml(language)}</span><button class=\"code-copy\" type=\"button\" aria-label=\"Copy code\">Copy</button></div>\n  <pre><code class=\"language-{MarkdownRenderer.EscapeHtml(language)}\">{escaped}</code></pre>\n</div>\n";
    }

    private static string RenderLayout(
        PageInfo page,
        List<PageInfo> guidePages,
        List<PageInfo> docsPages,
        ApiModel api,
        string? inlineSearchJson,
        string repositoryRoot)
    {
        var builder = new StringBuilder();
        var cssHref = LinkRewriter.RelativeUrl(page.OutputPath, "assets/site.css");
        var homeHref = LinkRewriter.RelativeUrl(page.OutputPath, "index.html");
        var title = page.Section == "home" ? page.Title : page.Title + " · Elsie";

        builder.Append("<!DOCTYPE html>\n<html lang=\"en\">\n<head>\n<meta charset=\"utf-8\">\n");
        builder.Append("<meta name=\"viewport\" content=\"width=device-width, initial-scale=1\">\n");
        builder.Append("<title>").Append(MarkdownRenderer.EscapeHtml(title)).Append("</title>\n");
        builder.Append("<meta name=\"description\" content=\"").Append(MarkdownRenderer.EscapeHtml(page.Description)).Append("\">\n");
        builder.Append("<meta name=\"color-scheme\" content=\"light dark\">\n");
        builder.Append("<link rel=\"stylesheet\" href=\"").Append(MarkdownRenderer.EscapeHtml(cssHref)).Append("\">\n");
        builder.Append("<script>try{var t=localStorage.getItem('elsie-theme');if(t==='dark'||t==='light')document.documentElement.dataset.theme=t;}catch(e){}</script>\n");
        builder.Append("</head>\n<body>\n");
        builder.Append("<a class=\"skip-link\" href=\"#main\">Skip to content</a>\n");
        builder.Append("<header class=\"topbar\">\n");
        builder.Append("<a class=\"brand\" href=\"").Append(MarkdownRenderer.EscapeHtml(homeHref)).Append("\"><span class=\"brand-mark\" aria-hidden=\"true\">E</span>Elsie</a>\n");
        builder.Append("<span class=\"topbar-tagline\">HTTP modules for .NET 10</span>\n");
        builder.Append("<nav class=\"topbar-links\" aria-label=\"Primary\">\n");
        AppendTopbarLink(builder, page, "guide", LinkRewriter.RelativeUrl(page.OutputPath, "guide/index.html"), "Guide");
        AppendTopbarLink(builder, page, "docs", LinkRewriter.RelativeUrl(page.OutputPath, "docs/getting-started.html"), "Docs");
        AppendTopbarLink(builder, page, "api", LinkRewriter.RelativeUrl(page.OutputPath, "api/index.html"), "API");
        builder.Append("</nav>\n");
        builder.Append("<div class=\"topbar-actions\">\n");
        builder.Append("<button class=\"theme-toggle\" type=\"button\" aria-label=\"Switch theme\">Dark</button>\n");
        builder.Append("<button class=\"menu-toggle\" type=\"button\" aria-label=\"Toggle navigation\" aria-controls=\"sidebar\" aria-expanded=\"false\">☰</button>\n");
        builder.Append("</div>\n</header>\n");
        builder.Append("<div class=\"layout").Append(page.ShowSidebar ? string.Empty : " no-sidebar").Append("\">\n");

        if (page.ShowSidebar)
        {
            builder.Append("<aside class=\"sidebar\" id=\"sidebar\"><nav class=\"site-nav\" aria-label=\"Documentation\">\n");
            builder.Append("<div class=\"nav-section\"><div class=\"nav-heading\">Guide</div><ul>\n");
            foreach (var guidePage in guidePages)
            {
                AppendNavLink(builder, page, guidePage.OutputPath, guidePage.Title);
            }

            builder.Append("</ul></div>\n");

            builder.Append("<div class=\"nav-section\"><div class=\"nav-heading\">Docs</div><ul>\n");
            foreach (var docPage in docsPages)
            {
                AppendNavLink(builder, page, docPage.OutputPath, docPage.Title);
            }

            builder.Append("</ul></div>\n");

            builder.Append("<div class=\"nav-section\"><div class=\"nav-heading\">API</div><ul>\n");
            AppendNavLink(builder, page, "api/index.html", "All API types");
            foreach (var apiNamespace in api.Namespaces)
            {
                var nsHref = LinkRewriter.RelativeUrl(page.OutputPath, apiNamespace.PagePath);
                var isActiveNamespace = page.ActiveNamespace == apiNamespace.Name;
                var nsClass = "nav-ns";
                if (isActiveNamespace)
                {
                    nsClass += " active";
                }

                var nsCurrent = page.OutputPath == apiNamespace.PagePath ? " aria-current=\"page\"" : isActiveNamespace ? " aria-current=\"true\"" : string.Empty;
                builder.Append("<li><a class=\"").Append(nsClass).Append('"').Append(nsCurrent).Append(" href=\"").Append(MarkdownRenderer.EscapeHtml(nsHref)).Append("\">").Append(MarkdownRenderer.EscapeHtml(string.IsNullOrEmpty(apiNamespace.Name) ? "global" : apiNamespace.Name)).Append("</a>");
                if (isActiveNamespace)
                {
                    builder.Append("<ul class=\"nav-types\">");
                    foreach (var type in apiNamespace.Types)
                    {
                        AppendApiTypeNavLink(builder, page, type);
                    }

                    builder.Append("</ul>");
                }

                builder.Append("</li>\n");
            }

            builder.Append("</ul></div>\n</nav></aside>\n");
        }

        builder.Append("<main id=\"main\" class=\"content\" tabindex=\"-1\">\n");
        builder.Append(page.Body);
        if (page.Section is "guide" or "docs" && page.SourcePath is not null)
        {
            var editUrl = LinkRewriter.RepositoryBase + "/blob/main/" + EscapeUrlPath(page.SourcePath);
            builder.Append("<div class=\"doc-footer\"><a href=\"").Append(MarkdownRenderer.EscapeHtml(editUrl)).Append("\">Edit this page on GitHub</a>");
            if (page.Section == "guide")
            {
                builder.Append("<a href=\"").Append(MarkdownRenderer.EscapeHtml(LinkRewriter.RelativeUrl(page.OutputPath, "guide/index.html"))).Append("\">All guide pages</a>");
            }
            else
            {
                builder.Append("<a href=\"").Append(MarkdownRenderer.EscapeHtml(LinkRewriter.RelativeUrl(page.OutputPath, "docs/getting-started.html"))).Append("\">Reference docs</a>");
            }

            builder.Append("</div>\n");
        }

        builder.Append("</main>\n</div>\n");
        builder.Append("<footer class=\"site-footer\">Elsie documentation · <a href=\"https://github.com/WavestormSoftware/Elsie\">GitHub</a> · <a href=\"https://www.nuget.org/packages/Elsie\">NuGet</a> · <a href=\"").Append(MarkdownRenderer.EscapeHtml(LinkRewriter.RelativeUrl(page.OutputPath, "api/index.html"))).Append("\">API reference</a> · MIT License</footer>\n");
        if (inlineSearchJson is not null)
        {
            builder.Append("<script type=\"application/json\" id=\"search-data\">").Append(inlineSearchJson).Append("</script>\n");
        }

        builder.Append("<script>").Append(SiteAssets.InlineScript).Append("</script>\n");
        builder.Append("</body>\n</html>\n");
        return builder.ToString();
    }

    private static void AppendTopbarLink(StringBuilder builder, PageInfo page, string section, string href, string label)
    {
        builder.Append("<a href=\"").Append(MarkdownRenderer.EscapeHtml(href)).Append('"');
        if (page.Section == section)
        {
            builder.Append(" aria-current=\"page\"");
        }

        builder.Append('>').Append(MarkdownRenderer.EscapeHtml(label)).Append("</a>\n");
    }

    private static void AppendNavLink(StringBuilder builder, PageInfo page, string targetPath, string title)
    {
        var href = LinkRewriter.RelativeUrl(page.OutputPath, targetPath);
        var active = page.OutputPath == targetPath;
        builder.Append("<li><a");
        if (active)
        {
            builder.Append(" class=\"active\" aria-current=\"page\"");
        }

        builder.Append(" href=\"").Append(MarkdownRenderer.EscapeHtml(href)).Append("\">").Append(MarkdownRenderer.EscapeHtml(title)).Append("</a></li>\n");
    }

    private static void AppendApiTypeNavLink(StringBuilder builder, PageInfo page, ApiType type)
    {
        var href = LinkRewriter.RelativeUrl(page.OutputPath, type.PagePath);
        var active = page.OutputPath == type.PagePath;
        builder.Append("<li><a");
        if (active)
        {
            builder.Append(" class=\"active\" aria-current=\"page\"");
        }

        builder.Append(" href=\"").Append(MarkdownRenderer.EscapeHtml(href)).Append("\">").Append(MarkdownRenderer.EscapeHtml(type.DisplayName)).Append("</a></li>\n");
    }

    private static string EscapeJsonForHtml(string json)
    {
        return json.Replace("<", "\\u003c", StringComparison.Ordinal)
            .Replace(">", "\\u003e", StringComparison.Ordinal)
            .Replace("&", "\\u0026", StringComparison.Ordinal);
    }

    private static string EscapeUrlPath(string path) =>
        string.Join('/', path.Split('/').Select(Uri.EscapeDataString));

    private static string HumanizeFile(string fileName)
    {
        var name = Path.GetFileNameWithoutExtension(fileName).Replace('-', ' ').Replace('_', ' ');
        return string.Join(' ', name.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(word => char.ToUpperInvariant(word[0]) + word[1..]));
    }

    private static void WriteText(string path, string content)
    {
        File.WriteAllText(path, content, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
    }

    private sealed class PageInfo
    {
        public required string Title { get; init; }
        public required string OutputPath { get; init; }
        public string? SourcePath { get; init; }
        public string? SourceAbsolutePath { get; init; }
        public string? Markdown { get; init; }
        public string Description { get; init; } = string.Empty;
        public required string Section { get; init; }
        public string Body { get; set; } = string.Empty;
        public bool ShowSidebar { get; init; }
        public string? ActiveNamespace { get; init; }
    }
}
