using System.Data.Common;
using Elsie.Data;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Elsie.Data.Tests;

[Collection("Elsie.Data")]
public class DataMappingTests
{
    public sealed record ProductRecord(int Id, string Name, decimal Price, string? Note);

    public sealed class ProductClass
    {
        public int Id { get; set; }

        public string Name { get; set; } = string.Empty;

        public decimal Price { get; set; }

        public string? Note { get; set; }
    }

    public sealed record Widget(int Id, string Name);

    public sealed record NullRow(int Id, int? N, string? S);

    private static async Task CreateProductsAsync(ElsieDb db)
    {
        await db.ExecuteAsync(
            "CREATE TABLE products (id INTEGER PRIMARY KEY, name TEXT NOT NULL, price TEXT NOT NULL, note TEXT NULL)");
        await db.ExecuteAsync(
            "INSERT INTO products (id, name, price, note) VALUES (@id, @name, @price, @note)",
            new { id = 1, name = "Widget", price = 12.50m, note = (string?)null });
        await db.ExecuteAsync(
            "INSERT INTO products (id, name, price, note) VALUES (@id, @name, @price, @note)",
            new { id = 2, name = "Gadget", price = 3.75m, note = "on sale" });
    }

    [Fact]
    public async Task Maps_records_classes_tuples_and_scalars_by_column_name()
    {
        await using var database = new SqliteTestDatabase();
        await using var db = database.CreateDb();
        await CreateProductsAsync(db);

        var records = await db.QueryAsync<ProductRecord>(
            "SELECT id, name, price, note FROM products ORDER BY id");
        Assert.Equal(2, records.Count);
        Assert.Equal(new ProductRecord(1, "Widget", 12.50m, null), records[0]);
        Assert.Equal("on sale", records[1].Note);

        var classes = await db.QueryAsync<ProductClass>(
            "SELECT ID, NAME, PRICE, NOTE FROM products ORDER BY ID");
        Assert.Equal(2, classes.Count);
        Assert.Equal(2, classes[1].Id);
        Assert.Equal("Gadget", classes[1].Name);
        Assert.Equal(3.75m, classes[1].Price);
        Assert.Equal("on sale", classes[1].Note);

        var tuple = await db.QueryAsync<(int Id, string Name)>(
            "SELECT id, name FROM products ORDER BY id");
        Assert.Equal([(1, "Widget"), (2, "Gadget")], tuple);

        var names = await db.QueryAsync<string>("SELECT name FROM products ORDER BY id");
        Assert.Equal(["Widget", "Gadget"], names);

        var prices = await db.QueryAsync<decimal>("SELECT price FROM products ORDER BY id");
        Assert.Equal([12.50m, 3.75m], prices);
    }

    [Fact]
    public async Task Parameter_object_dictionary_params_and_raw_connection_extensions_bind_values()
    {
        await using var database = new SqliteTestDatabase();
        await using var db = database.CreateDb();
        await CreateProductsAsync(db);

        var inserted = await db.ExecuteAsync(
            "INSERT INTO products (id, name, price, note) VALUES (@id, @name, @price, @note)",
            new Dictionary<string, object?>
            {
                ["@id"] = 3,
                ["name"] = "Sprocket",
                ["price"] = 4.25m,
                ["note"] = null
            });
        Assert.Equal(1, inserted);

        await db.ExecuteAsync(
            "INSERT INTO products (id, name, price, note) VALUES (@id, @name, @price, @note)",
            ("id", 4),
            ("name", "Cog"),
            ("price", 1.10m),
            ("note", "bulk"));
        await db.ExecuteAsync(
            "INSERT INTO products (id, name, price, note) VALUES (@id, @name, @price, @note)",
            new { id = 5, name = "Spring", price = 9.99m, note = "new" },
            CancellationToken.None);

        var count = await db.ExecuteScalarAsync<long>("SELECT COUNT(*) FROM products");
        Assert.Equal(5L, count);

        var named = await db.QueryFirstAsync<string>(
            "SELECT name FROM products WHERE id = @id AND note IS NULL",
            ("id", 3));
        Assert.Equal("Sprocket", named);

        await using var raw = new SqliteConnection(database.ConnectionString);
        Assert.Equal(System.Data.ConnectionState.Closed, raw.State);
        var rawCount = await raw.ExecuteScalarAsync<long>(
            "SELECT COUNT(*) FROM products WHERE CAST(price AS REAL) >= CAST(@min AS REAL)",
            new { min = 4m });
        Assert.Equal(3L, rawCount);
        Assert.Equal(System.Data.ConnectionState.Closed, raw.State);

        var rawName = await raw.QueryFirstAsync<string>(
            "SELECT name FROM products WHERE id = @id",
            new { id = 4 });
        Assert.Equal("Cog", rawName);
    }

    [Fact]
    public async Task Dates_decimals_and_nulls_roundtrip()
    {
        await using var database = new SqliteTestDatabase();
        await using var db = database.CreateDb();
        await db.ExecuteAsync(
            "CREATE TABLE events (id INTEGER PRIMARY KEY, occurred_at TEXT NOT NULL, amount TEXT NOT NULL, ratio REAL NOT NULL, flag INTEGER NOT NULL)");
        var occurred = new DateTime(2025, 2, 3, 4, 5, 6, DateTimeKind.Utc);
        await db.ExecuteAsync(
            "INSERT INTO events (id, occurred_at, amount, ratio, flag) VALUES (@id, @occurred, @amount, @ratio, @flag)",
            new { id = 1, occurred, amount = 123456.78m, ratio = 0.25, flag = true });

        var row = await db.QuerySingleAsync<EventRow>(
            "SELECT id, occurred_at, amount, ratio, flag FROM events");
        Assert.NotNull(row);
        Assert.Equal(occurred, row.OccurredAt);
        Assert.Equal(123456.78m, row.Amount);
        Assert.Equal(0.25, row.Ratio);
        Assert.True(row.Flag);

        await db.ExecuteAsync("CREATE TABLE nulls (id INTEGER, n INTEGER NULL, s TEXT NULL)");
        await db.ExecuteAsync("INSERT INTO nulls (id, n, s) VALUES (1, NULL, NULL)");
        var nulls = await db.QuerySingleAsync<NullRow>("SELECT id, n, s FROM nulls");
        Assert.NotNull(nulls);
        Assert.Equal(1, nulls.Id);
        Assert.Null(nulls.N);
        Assert.Null(nulls.S);

        Assert.Null(await db.ExecuteScalarAsync<int?>("SELECT NULL"));
        var nullableList = await db.QueryAsync<int?>("SELECT n FROM nulls");
        Assert.Equal([null], nullableList);

        var exception = await Assert.ThrowsAsync<ElsieDataMappingException>(() =>
            db.QueryAsync<int>("SELECT n FROM nulls"));
        Assert.Equal("n", exception.ColumnName);
        Assert.Equal(typeof(int), exception.TargetType);
        Assert.Contains("NULL", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Column_prefix_is_ignored_for_matching_and_unknown_columns_throw_clear_error()
    {
        await using var database = new SqliteTestDatabase();
        await using var db = database.CreateDb(o => o.ColumnPrefix = "W_");
        await db.ExecuteAsync("CREATE TABLE widgets (w_id INTEGER, w_NAME TEXT, bogus TEXT)");
        await db.ExecuteAsync("INSERT INTO widgets (w_id, w_NAME, bogus) VALUES (1, 'sprocket', 'x')");

        var widget = await db.QuerySingleAsync<Widget>("SELECT w_id, w_NAME FROM widgets");
        Assert.Equal(new Widget(1, "sprocket"), widget);

        var exception = await Assert.ThrowsAsync<ElsieDataMappingException>(() =>
            db.QueryAsync<Widget>("SELECT w_id, w_NAME, bogus FROM widgets"));
        Assert.Equal("bogus", exception.ColumnName);
        Assert.Equal(typeof(Widget), exception.TargetType);
        Assert.Contains("bogus", exception.Message, StringComparison.Ordinal);
        Assert.Contains("Widget", exception.Message, StringComparison.Ordinal);
        Assert.Contains("ColumnPrefix", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Mapping_metadata_and_plans_are_cached_for_repeated_queries()
    {
        await using var database = new SqliteTestDatabase();
        await using var db = database.CreateDb();
        await db.ExecuteAsync("CREATE TABLE widgets (id INTEGER, name TEXT)");
        await db.ExecuteAsync("INSERT INTO widgets (id, name) VALUES (1, 'a')");

        _ = await db.QueryAsync<Widget>("SELECT id, name FROM widgets");
        var plans = ElsieRowMapper.PlanCacheCount;
        var metadata = ElsieRowMapper.MetadataCacheCount;

        _ = await db.QueryAsync<Widget>("SELECT id, name FROM widgets");
        _ = await db.QuerySingleAsync<Widget>("SELECT id, name FROM widgets");

        Assert.Equal(plans, ElsieRowMapper.PlanCacheCount);
        Assert.Equal(metadata, ElsieRowMapper.MetadataCacheCount);
    }

    [Fact]
    public async Task First_single_and_single_or_default_follow_empty_and_multiple_row_rules()
    {
        await using var database = new SqliteTestDatabase();
        await using var db = database.CreateDb();
        await CreateProductsAsync(db);

        Assert.Null(await db.QueryFirstAsync<ProductRecord>("SELECT id, name, price, note FROM products WHERE id = -1"));
        Assert.Null(await db.QueryFirstAsync<int?>("SELECT id FROM products WHERE id = -1"));
        var first = await db.QueryFirstAsync<ProductRecord>("SELECT id, name, price, note FROM products ORDER BY id");
        Assert.Equal(1, first!.Id);

        var single = await db.QuerySingleAsync<ProductRecord>("SELECT id, name, price, note FROM products WHERE id = 2");
        Assert.Equal("Gadget", single!.Name);
        Assert.Null(await db.QuerySingleOrDefaultAsync<ProductRecord>("SELECT id, name, price, note FROM products WHERE id = -1"));

        var noRows = await Assert.ThrowsAsync<ElsieDataException>(() =>
            db.QuerySingleAsync<ProductRecord>("SELECT id, name, price, note FROM products WHERE id = -1"));
        Assert.Contains("no rows", noRows.Message, StringComparison.OrdinalIgnoreCase);

        await Assert.ThrowsAsync<ElsieDataMultipleRowsException>(() =>
            db.QuerySingleAsync<ProductRecord>("SELECT id, name, price, note FROM products"));
        await Assert.ThrowsAsync<ElsieDataMultipleRowsException>(() =>
            db.QuerySingleOrDefaultAsync<ProductRecord>("SELECT id, name, price, note FROM products"));
        await Assert.ThrowsAsync<ElsieDataMultipleRowsException>(() =>
            db.QuerySingleAsync<(int Id, string Name)>("SELECT id, name FROM products"));
    }

    [Fact]
    public async Task Mapping_a_tuple_with_the_wrong_column_count_throws_clear_error()
    {
        await using var database = new SqliteTestDatabase();
        await using var db = database.CreateDb();
        await db.ExecuteAsync("CREATE TABLE widgets (id INTEGER, name TEXT, extra TEXT)");
        await db.ExecuteAsync("INSERT INTO widgets (id, name, extra) VALUES (1, 'a', 'b')");

        var exception = await Assert.ThrowsAsync<ElsieDataMappingException>(() =>
            db.QueryAsync<(int Id, string Name)>("SELECT id, name, extra FROM widgets"));
        Assert.Contains("expects 2 columns", exception.Message, StringComparison.Ordinal);
        Assert.Contains("returned 3 columns", exception.Message, StringComparison.Ordinal);
    }

    public sealed record EventRow(int Id, DateTime OccurredAt, decimal Amount, double Ratio, bool Flag);
}
