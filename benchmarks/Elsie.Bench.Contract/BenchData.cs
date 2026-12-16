using System.Text;
using System.Text.Json;

namespace Elsie.Bench.Contract;

/// <summary>Shared wire contract for every benchmark app. Every framework must return these bytes exactly.</summary>
public static class BenchData
{
    public const string PlainText = "Hello, World!";
    public const string JsonBody = "{\"message\":\"Hello, World!\"}";
    public const string ParamBody = "user:42";
    public const string QueryBody = "{\"name\":\"Ada\",\"role\":\"admin\"}";
    public const string EchoRequestBody = "{\"name\":\"Ada\",\"age\":37}";
    public const string JsonListBody =
        "[{\"id\":1,\"name\":\"Item 1\"},{\"id\":2,\"name\":\"Item 2\"},{\"id\":3,\"name\":\"Item 3\"}," +
        "{\"id\":4,\"name\":\"Item 4\"},{\"id\":5,\"name\":\"Item 5\"},{\"id\":6,\"name\":\"Item 6\"}," +
        "{\"id\":7,\"name\":\"Item 7\"},{\"id\":8,\"name\":\"Item 8\"},{\"id\":9,\"name\":\"Item 9\"}," +
        "{\"id\":10,\"name\":\"Item 10\"}]";

    public const string HeaderName = "X-Benchmark";
    public const string HeaderValue = "elsie";
    public const string CookieName = "bench";
    public const string CookieValue = "1";

    public static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public static readonly MessageDto Message = new(PlainText);
    public static readonly QueryDto Query = new("Ada", "admin");
    public static readonly EchoDto Echo = new("Ada", 37);

    public static readonly ItemDto[] Items =
        Enumerable.Range(1, 10).Select(i => new ItemDto(i, "Item " + i.ToString())).ToArray();

    public static readonly byte[] PlainTextBytes = Encoding.UTF8.GetBytes(PlainText);
    public static readonly byte[] JsonBodyBytes = Encoding.UTF8.GetBytes(JsonBody);
    public static readonly byte[] ParamBodyBytes = Encoding.UTF8.GetBytes(ParamBody);
    public static readonly byte[] QueryBodyBytes = Encoding.UTF8.GetBytes(QueryBody);
    public static readonly byte[] EchoRequestBodyBytes = Encoding.UTF8.GetBytes(EchoRequestBody);
    public static readonly byte[] JsonListBodyBytes = Encoding.UTF8.GetBytes(JsonListBody);
}

public sealed record MessageDto(string Message);

public sealed record QueryDto(string Name, string Role);

public sealed record EchoDto(string Name, int Age);

public sealed record ItemDto(int Id, string Name);
