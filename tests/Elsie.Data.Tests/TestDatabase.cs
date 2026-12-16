using Elsie.Data;
using Elsie.Data.Sqlite;

namespace Elsie.Data.Tests;

internal sealed class SqliteTestDatabase : IAsyncDisposable
{
    private readonly string _path = Path.Combine(
        Path.GetTempPath(),
        $"elsie-data-{Guid.NewGuid():N}.db");

    public string ConnectionString => $"Data Source={_path};Pooling=False";

    public ElsieDataOptions Options(Action<ElsieDataOptions>? configure = null)
    {
        var options = new ElsieDataOptions();
        options.UseSqlite(ConnectionString);
        configure?.Invoke(options);
        return options;
    }

    public ElsieDb CreateDb(Action<ElsieDataOptions>? configure = null)
    {
        var options = Options(configure);
        return new ElsieDb(new ElsieDbConnectionFactory(options), options);
    }

    public ValueTask DisposeAsync()
    {
        TryDelete(_path);
        TryDelete(_path + "-wal");
        TryDelete(_path + "-shm");
        TryDelete(_path + "-journal");
        return ValueTask.CompletedTask;
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }
}
