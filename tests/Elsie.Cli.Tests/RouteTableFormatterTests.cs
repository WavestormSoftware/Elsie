using System.Text.Json;
using Xunit;

namespace Elsie.Cli.Tests;

public class RouteTableFormatterTests
{
    private static readonly RouteEntry[] s_entries =
    [
        new("POST", "/api/todos", "TodosModule", "Program.cs"),
        new("GET", "/hello/{name}", "AppModule", "Program.cs"),
        new("GET", "/", "AppModule", null),
        new("DELETE", "/api/todos/{id}", "TodosModule", "Program.cs")
    ];

    [Fact]
    public void Human_output_groups_by_method_and_sorts_paths()
    {
        var text = RouteTableFormatter.FormatHuman(s_entries);
        var lines = text.Split(Environment.NewLine);

        Assert.Equal("Routes (4)", lines[0]);
        Assert.Contains("GET (2)", text, StringComparison.Ordinal);
        Assert.Contains("POST (1)", text, StringComparison.Ordinal);
        Assert.Contains("DELETE (1)", text, StringComparison.Ordinal);
        Assert.True(text.IndexOf("GET (2)", StringComparison.Ordinal) < text.IndexOf("POST (1)", StringComparison.Ordinal));
        Assert.True(text.IndexOf("POST (1)", StringComparison.Ordinal) < text.IndexOf("DELETE (1)", StringComparison.Ordinal));
        Assert.Contains("METHOD", text, StringComparison.Ordinal);
        Assert.Contains("HANDLER", text, StringComparison.Ordinal);
        Assert.Contains("FILE", text, StringComparison.Ordinal);
        Assert.Contains("AppModule", text, StringComparison.Ordinal);
        Assert.Contains("TodosModule", text, StringComparison.Ordinal);
        Assert.Contains("Program.cs", text, StringComparison.Ordinal);
        Assert.Contains(lines, l => l.TrimStart().StartsWith("GET", StringComparison.Ordinal)
            && l.Contains("AppModule", StringComparison.Ordinal)
            && l.TrimEnd().EndsWith("-", StringComparison.Ordinal));

        var rootIndex = text.IndexOf("  GET     /", StringComparison.Ordinal);
        var helloIndex = text.IndexOf("  GET     /hello/{name}", StringComparison.Ordinal);
        Assert.True(rootIndex >= 0 && helloIndex > rootIndex);
    }

    [Fact]
    public void Json_output_is_sorted_and_camel_case()
    {
        var json = RouteTableFormatter.FormatJson(s_entries);
        using var document = JsonDocument.Parse(json);
        var routes = document.RootElement.EnumerateArray().ToArray();

        Assert.Equal(4, routes.Length);
        Assert.Equal("GET", routes[0].GetProperty("method").GetString());
        Assert.Equal("/", routes[0].GetProperty("path").GetString());
        Assert.Equal("AppModule", routes[0].GetProperty("handler").GetString());
        Assert.Equal(JsonValueKind.Null, routes[0].GetProperty("file").ValueKind);
        Assert.Equal("/hello/{name}", routes[1].GetProperty("path").GetString());
        Assert.Equal("POST", routes[2].GetProperty("method").GetString());
        Assert.Equal("DELETE", routes[3].GetProperty("method").GetString());
    }

    [Fact]
    public void Empty_routes_are_reported_clearly()
    {
        Assert.Equal("No routes found.", RouteTableFormatter.FormatHuman([]));
        Assert.Equal("[]", RouteTableFormatter.FormatJson([]));
    }
}
