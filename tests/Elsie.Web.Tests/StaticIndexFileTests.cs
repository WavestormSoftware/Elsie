using System.Net;
using Elsie.Web;
using Xunit;

namespace Elsie.Web.Tests;

public class StaticIndexFileTests
{
    private static string CreateSite()
    {
        var root = Path.Combine(Path.GetTempPath(), "elsie-site-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(root, "sub"));
        File.WriteAllText(Path.Combine(root, "index.html"), "<h1>root</h1>");
        File.WriteAllText(Path.Combine(root, "sub", "index.html"), "<h1>sub</h1>");
        return root;
    }

    [Fact]
    public async Task Static_files_serve_index_html_for_root_and_directories()
    {
        var root = CreateSite();
        await using var server = await ElsieApp.Create()
            .QuietConsole(false)
            .Listen(IPAddress.Loopback, 0)
            .Configure(o => o.ScanEntryAssembly = false)
            .StaticFiles(s => s.Root = root)
            .StartAsync();
        using var client = server.CreateClient();

        using var rootResponse = await client.GetAsync("/");
        Assert.Equal(HttpStatusCode.OK, rootResponse.StatusCode);
        Assert.Equal("<h1>root</h1>", await rootResponse.Content.ReadAsStringAsync());

        using var subResponse = await client.GetAsync("/sub");
        Assert.Equal(HttpStatusCode.OK, subResponse.StatusCode);
        Assert.Equal("<h1>sub</h1>", await subResponse.Content.ReadAsStringAsync());

        using var missing = await client.GetAsync("/nope/");
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
    }
}
