using System.Net;
using Elsie.Bench.Contract;
using GenHTTP.Api.Protocol;
using GenHTTP.Engine.Internal;
using GenHTTP.Modules.Functional;

var url = Environment.GetEnvironmentVariable("BENCH_URL") ?? "http://127.0.0.1:5000";
var port = new Uri(url).Port;

var api = Inline.Create()
    .Get("/plaintext", () => BenchData.PlainText)
    .Get("/json", () => BenchData.Message)
    .Get("/users/:id", (string id) => "user:" + id)
    .Get("/query", (string name, string role) => new QueryDto(name, role))
    .Post("/echo", (EchoDto body) => body)
    .Get("/header-cookie", (IRequest request) =>
        request.Respond()
            .Status(ResponseStatus.Ok)
            .Header(BenchData.HeaderName, BenchData.HeaderValue)
            .Cookie(BenchData.CookieName, BenchData.CookieValue, new CookieOptions { Path = new ByteString("/") })
            .Content(new GenHTTP.Modules.IO.Strings.StringContent(BenchData.PlainText))
            .Build())
    .Get("/json-list", () => BenchData.Items);

await Host.Create()
    .Handler(api)
    .Bind(IPAddress.Loopback, (ushort)port)
    .RunAsync();
