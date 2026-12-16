using System.Net;
using System.Net.Http.Json;
using Elsie.Web;
using Microsoft.Extensions.DependencyInjection;

namespace Elsie.Testing;

/// <summary>
/// Loopback HTTP test host over the real Elsie server (HTTP/1.1).
/// Disables entry-assembly module scan by default; register modules explicitly.
/// </summary>
public sealed class ElsieTestHost : IAsyncDisposable
{
    private readonly ElsieTestServer _server;

    private ElsieTestHost(ElsieTestServer server, HttpClient client)
    {
        _server = server;
        Client = client;
    }

    /// <summary>Gets the client.</summary>
    public HttpClient Client { get; }

    /// <summary>Bound loopback endpoints (raw-socket tests that must inspect wire framing).</summary>
    public IReadOnlyList<System.Net.IPEndPoint> Endpoints => _server.Endpoints;

    /// <summary>Creates .</summary>
    public static ElsieTestHost Create(Action<IServiceCollection> configure) =>
        CreateAsync(configure).GetAwaiter().GetResult();

    /// <summary>Creates .</summary>
    public static ElsieTestHost Create(
        Action<IServiceCollection> configure,
        Action<ElsieServerOptions>? serverOptions) =>
        CreateAsync(configure, serverOptions).GetAwaiter().GetResult();

    /// <summary>Creates async.</summary>
    public static async Task<ElsieTestHost> CreateAsync(Action<IServiceCollection> configure) =>
        await CreateAsync(configure, serverOptions: null).ConfigureAwait(false);

    /// <summary>Creates async.</summary>
    public static async Task<ElsieTestHost> CreateAsync(
        Action<IServiceCollection> configure,
        Action<ElsieServerOptions>? serverOptions)
    {
        ArgumentNullException.ThrowIfNull(configure);

        var app = ElsieApp.Create()
            .QuietConsole(false)
            .Listen(System.Net.IPAddress.Loopback, 0)
            .Configure(o => o.ScanEntryAssembly = false)
            .Services(configure);
        if (serverOptions is not null)
        {
            app = app.Server(serverOptions);
        }

        var server = await app.StartAsync().ConfigureAwait(false);
        return new ElsieTestHost(server, server.CreateClient());
    }

    /// <summary>Gets async.</summary>
    public Task<HttpResponseMessage> GetAsync(string path) => Client.GetAsync(path);

    /// <summary>Delete async.</summary>
    public Task<HttpResponseMessage> DeleteAsync(string path) => Client.DeleteAsync(path);

    /// <summary>Sends async.</summary>
    public Task<HttpResponseMessage> SendAsync(HttpRequestMessage request) => Client.SendAsync(request);

    /// <summary>Post json async&lt;t&gt;.</summary>
    public Task<HttpResponseMessage> PostJsonAsync<T>(string path, T body) =>
        Client.PostAsJsonAsync(path, body, ElsieJson.DefaultOptions);

    /// <summary>Put json async&lt;t&gt;.</summary>
    public Task<HttpResponseMessage> PutJsonAsync<T>(string path, T body) =>
        Client.PutAsJsonAsync(path, body, ElsieJson.DefaultOptions);

    /// <summary>Releases resources held by the instance.</summary>
    public async ValueTask DisposeAsync()
    {
        Client.Dispose();
        await _server.DisposeAsync().ConfigureAwait(false);
    }
}
