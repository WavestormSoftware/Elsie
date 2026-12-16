using System.Text;
using Elsie.Bench.Contract;

namespace Elsie.Bench.Load;

/// <summary>One request shape measured by the load generator.</summary>
public sealed record BenchCase(
    string Name,
    string Method,
    string Path,
    string? RequestBody,
    string? RequestContentType,
    int ExpectedStatus,
    byte[] ExpectedBody,
    bool CheckHeaderCookie);

public static class BenchCases
{
    public static readonly BenchCase[] All =
    [
        new("plaintext", "GET", "/plaintext", null, null, 200, BenchData.PlainTextBytes, false),
        new("json", "GET", "/json", null, null, 200, BenchData.JsonBodyBytes, false),
        new("param", "GET", "/users/42", null, null, 200, BenchData.ParamBodyBytes, false),
        new("query", "GET", "/query?name=Ada&role=admin", null, null, 200, BenchData.QueryBodyBytes, false),
        new("post-json", "POST", "/echo", BenchData.EchoRequestBody, "application/json", 200, Encoding.UTF8.GetBytes(BenchData.EchoRequestBody), false),
        new("header-cookie", "GET", "/header-cookie", null, null, 200, BenchData.PlainTextBytes, true),
        new("json-list", "GET", "/json-list", null, null, 200, BenchData.JsonListBodyBytes, false)
    ];

    public static BenchCase? Find(string name) =>
        All.FirstOrDefault(c => string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase));
}
