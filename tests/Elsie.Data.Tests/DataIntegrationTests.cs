using System.Diagnostics;
using Elsie.Data;
using Elsie.Data.Sqlite;
using Elsie.Endpoints;
using Elsie.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Primitives;
using Xunit;

namespace Elsie.Data.Tests;

[Collection("Elsie.Data")]
public class DataIntegrationTests
{
    private sealed class NotesModule : ElsieModule
    {
        public NotesModule()
        {
            Get("/seed", async (ctx, ct) =>
            {
                var db = ctx.Db();
                await db.ExecuteAsync(
                    "INSERT INTO notes (id, title) VALUES (@id, @title)",
                    new { id = 1, title = "from handler" },
                    ct);
                return ElsieResult.Text("seeded");
            });
            Get("/notes", async (ctx, ct) =>
            {
                var titles = await ctx.Db().QueryAsync<string>(
                    "SELECT title FROM notes ORDER BY id",
                    ct);
                return ElsieResult.Json(titles);
            });
        }
    }

    [Fact]
    public async Task Di_registers_scoped_db_and_handler_uses_ctx_db()
    {
        await using var database = new SqliteTestDatabase();
        await using (var setup = database.CreateDb())
        {
            await setup.ExecuteAsync("CREATE TABLE notes (id INTEGER PRIMARY KEY, title TEXT NOT NULL)");
        }

        await using var host = ElsieInMemoryHost.Create(s =>
        {
            s.AddElsieDataSqlite(database.ConnectionString);
            s.AddElsieModule<NotesModule>();
        });

        Assert.Equal("seeded", (await host.GetAsync("/seed")).ReadAsString());
        var notes = await host.GetAsync("/notes");
        Assert.Equal(200, notes.StatusCode);
        Assert.Contains("from handler", notes.ReadAsString(), StringComparison.Ordinal);
    }

    private sealed class ConnectionStringConfiguration(string? connectionString) : IConfiguration
    {
        public string? this[string key] { get => null; set { } }

        public IEnumerable<IConfigurationSection> GetChildren() => [];

        public IChangeToken GetReloadToken() => new CancellationChangeToken(CancellationToken.None);

        public IConfigurationSection GetSection(string key) => new Section(connectionString);

        private sealed class Section(string? connectionString) : IConfigurationSection
        {
            public string? this[string key] { get => key == "Default" ? connectionString : null; set { } }

            public string Key => "ConnectionStrings";

            public string Path => "ConnectionStrings:Default";

            public string? Value { get; set; }

            public IEnumerable<IConfigurationSection> GetChildren() => [];

            public IChangeToken GetReloadToken() => new CancellationChangeToken(CancellationToken.None);

            public IConfigurationSection GetSection(string key) => this;
        }
    }

    [Fact]
    public async Task Connection_string_can_come_from_configuration()
    {
        await using var database = new SqliteTestDatabase();
        var services = new ServiceCollection();
        var configuration = new ConnectionStringConfiguration(database.ConnectionString);
        services.AddElsieDataSqlite(configuration, "Default");
        await using var provider = services.BuildServiceProvider(new ServiceProviderOptions
        {
            ValidateScopes = true,
            ValidateOnBuild = true
        });
        await using (var scope = provider.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<IElsieDb>();
            Assert.Equal(1L, await db.ExecuteScalarAsync<long>("SELECT 1"));
            Assert.Equal(database.ConnectionString, db.Options.ConnectionString);
        }

        var missingServices = new ServiceCollection();
        Assert.Throws<InvalidOperationException>(() =>
            missingServices.AddElsieDataSqlite(new ConnectionStringConfiguration(null), "Default"));
    }

    [Fact]
    public async Task Per_scope_db_instances_are_distinct_and_use_connection_can_supply_a_connection()
    {
        await using var database = new SqliteTestDatabase();
        var services = new ServiceCollection();
        services.AddElsieDataSqlite(database.ConnectionString);
        await using var provider = services.BuildServiceProvider(new ServiceProviderOptions
        {
            ValidateScopes = true,
            ValidateOnBuild = true
        });

        await using (var scope = provider.CreateAsyncScope())
        {
            var first = scope.ServiceProvider.GetRequiredService<IElsieDb>();
            var second = scope.ServiceProvider.GetRequiredService<IElsieDb>();
            Assert.Same(first, second);
            await first.ExecuteAsync("CREATE TABLE notes (id INTEGER PRIMARY KEY, title TEXT NOT NULL)");
            Assert.NotNull(first.Connection);
        }

        await using (var scope = provider.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<IElsieDb>();
            Assert.Null(db.Connection);
            await db.ExecuteAsync("INSERT INTO notes (id, title) VALUES (1, 'scope')");
            Assert.Equal(1L, await db.ExecuteScalarAsync<long>("SELECT COUNT(*) FROM notes"));
        }

        await using (var custom = database.CreateDb())
        {
            var connection = new Microsoft.Data.Sqlite.SqliteConnection(database.ConnectionString);
            await connection.OpenAsync();
            custom.UseConnection(connection);
            Assert.Same(connection, custom.Connection);
            Assert.Equal(1L, await custom.ExecuteScalarAsync<long>("SELECT COUNT(*) FROM notes"));
            await custom.DisposeAsync();
            Assert.Equal(System.Data.ConnectionState.Open, connection.State);
            await connection.DisposeAsync();
        }
    }

    [Fact]
    public async Task Command_failure_reports_sql_and_parameters_and_can_hide_values()
    {
        await using var database = new SqliteTestDatabase();
        await using (var db = database.CreateDb())
        {
            const string sql = "INSERT INTO missing_table (id) VALUES (@id)";
            var exception = await Assert.ThrowsAsync<ElsieDbCommandException>(() =>
                db.ExecuteAsync(sql, new { id = 42, secret = "top-secret" }));
            Assert.Equal(sql, exception.CommandText);
            Assert.Equal(42, exception.Parameters["id"]);
            Assert.Equal("top-secret", exception.Parameters["secret"]);
            Assert.Contains(sql, exception.Message, StringComparison.Ordinal);
            Assert.Contains("@secret=top-secret", exception.Message, StringComparison.Ordinal);
            Assert.NotNull(exception.ProviderException);
            Assert.False(exception.IsTimeout);
        }

        await using (var db = database.CreateDb(o => o.HideParameterValues = true))
        {
            const string sql = "INSERT INTO missing_table (id) VALUES (@secret)";
            var exception = await Assert.ThrowsAsync<ElsieDbCommandException>(() =>
                db.ExecuteAsync(sql, new { secret = "top-secret" }));
            Assert.Equal("***", exception.Parameters["secret"]);
            Assert.DoesNotContain("top-secret", exception.Message, StringComparison.Ordinal);
            Assert.Contains("@secret=***", exception.Message, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task Statement_timeout_throws_clear_timeout_exception_without_hanging()
    {
        var options = new ElsieDataOptions { CommandTimeout = TimeSpan.FromMilliseconds(60) };
        await using var connection = new HangingDbConnection();
        await using var db = new ElsieDb(connection, options);
        var watch = Stopwatch.StartNew();

        var exception = await Assert.ThrowsAsync<ElsieDbCommandException>(() =>
            db.QueryFirstAsync<int>("SELECT hang(@x)", new { x = 7 }));

        watch.Stop();
        Assert.True(exception.IsTimeout);
        Assert.Equal(TimeSpan.FromMilliseconds(60), exception.CommandTimeout);
        Assert.Contains("timed out", exception.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("SELECT hang(@x)", exception.CommandText);
        Assert.Equal(7, exception.Parameters["x"]);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(2), $"Expected bounded timeout, got {watch.Elapsed}.");
    }

    [Fact]
    public void Options_validate_provider_and_timeout()
    {
        Assert.Throws<InvalidOperationException>(() => new ElsieDbConnectionFactory(new ElsieDataOptions()));
        Assert.Throws<InvalidOperationException>(() => new ElsieDbConnectionFactory(new ElsieDataOptions
        {
            ProviderFactory = Microsoft.Data.Sqlite.SqliteFactory.Instance
        }));
        Assert.Throws<ArgumentOutOfRangeException>(() => new ElsieDbConnectionFactory(new ElsieDataOptions
        {
            ConnectionFactory = () => new Microsoft.Data.Sqlite.SqliteConnection(),
            CommandTimeout = TimeSpan.Zero
        }));
    }
}
