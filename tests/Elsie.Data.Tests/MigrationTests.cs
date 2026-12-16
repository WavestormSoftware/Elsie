using Elsie.Data;
using Xunit;

namespace Elsie.Data.Tests;

[Collection("Elsie.Data")]
public class MigrationTests
{
    private sealed class SeedMigration : ElsieMigration
    {
        public SeedMigration(string id)
            : base(id)
        {
        }

        public override async Task UpAsync(IElsieDb db, CancellationToken cancellationToken = default)
        {
            await db.ExecuteAsync(
                "INSERT INTO notes (id, title) VALUES (@id, @title)",
                new { id = 1, title = "from class migration" },
                cancellationToken);
        }
    }

    private static async Task<bool> TableExistsAsync(ElsieDb db, string name) =>
        await db.ExecuteScalarAsync<long>(
            "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = @name",
            new { name }) > 0;

    [Fact]
    public async Task Dry_run_lists_pending_in_order_and_writes_nothing()
    {
        await using var database = new SqliteTestDatabase();
        await using var db = database.CreateDb();
        var runner = new ElsieMigrationRunner(db);
        var migrations = new IElsieMigration[]
        {
            new ElsieSqlMigration("10_seed", "INSERT INTO notes (id, title) VALUES (2, 'ten')"),
            new ElsieSqlMigration("001_create_notes", "CREATE TABLE notes (id INTEGER PRIMARY KEY, title TEXT NOT NULL)"),
            new ElsieSqlMigration("2_create_index", "CREATE INDEX idx_notes_title ON notes(title)"),
            new SeedMigration("20_seed_class")
        };

        var result = await runner.DryRunAsync(migrations);

        Assert.True(result.DryRun);
        Assert.Empty(result.Applied);
        Assert.Empty(result.Skipped);
        Assert.Equal(
            ["001_create_notes", "2_create_index", "10_seed", "20_seed_class"],
            result.Pending);
        Assert.False(await TableExistsAsync(db, "notes"));
        Assert.False(await TableExistsAsync(db, ElsieMigrationRunner.DefaultJournalTable));
    }

    [Fact]
    public async Task Migrations_apply_in_numeric_order_are_journaled_and_rerun_is_idempotent()
    {
        await using var database = new SqliteTestDatabase();
        await using var db = database.CreateDb();
        var runner = new ElsieMigrationRunner(db);
        var migrations = new IElsieMigration[]
        {
            new ElsieSqlMigration("10_seed", "INSERT INTO notes (id, title) VALUES (2, 'ten')"),
            new ElsieSqlMigration("001_create_notes", "CREATE TABLE notes (id INTEGER PRIMARY KEY, title TEXT NOT NULL)"),
            new ElsieSqlMigration("2_create_index", "CREATE INDEX idx_notes_title ON notes(title)"),
            new SeedMigration("20_seed_class")
        };

        var first = await runner.RunAsync(migrations);

        Assert.False(first.DryRun);
        Assert.Equal(
            ["001_create_notes", "2_create_index", "10_seed", "20_seed_class"],
            first.Applied);
        Assert.Empty(first.Skipped);
        Assert.Empty(first.Pending);
        var titles = await db.QueryAsync<string>("SELECT title FROM notes ORDER BY id");
        Assert.Equal(["from class migration", "ten"], titles);

        var journal = await db.QueryAsync<string>(
            $"SELECT id FROM {ElsieMigrationRunner.DefaultJournalTable}");
        Assert.Equal(4, journal.Count);
        Assert.Contains("001_create_notes", journal);
        Assert.Contains("20_seed_class", journal);

        var second = await runner.RunAsync(migrations);
        Assert.Empty(second.Applied);
        Assert.Empty(second.Pending);
        Assert.Equal(
            ["001_create_notes", "2_create_index", "10_seed", "20_seed_class"],
            second.Skipped);
        Assert.Equal(["from class migration", "ten"], await db.QueryAsync<string>("SELECT title FROM notes ORDER BY id"));
    }

    [Fact]
    public async Task Failing_migration_rolls_back_and_is_not_journaled()
    {
        await using var database = new SqliteTestDatabase();
        await using var db = database.CreateDb();
        var runner = new ElsieMigrationRunner(db);
        var migrations = new IElsieMigration[]
        {
            new ElsieSqlMigration("001_create_notes", "CREATE TABLE notes (id INTEGER PRIMARY KEY, title TEXT NOT NULL)"),
            new ElsieSqlMigration(
                "2_bad",
                "INSERT INTO notes (id, title) VALUES (1, 'inline'); INSERT INTO missing_table (id) VALUES (2)"),
            new ElsieSqlMigration("3_seed", "INSERT INTO notes (id, title) VALUES (3, 'later')")
        };

        var exception = await Assert.ThrowsAsync<ElsieDbCommandException>(() => runner.RunAsync(migrations));
        Assert.Contains("missing_table", exception.CommandText, StringComparison.Ordinal);

        var journal = await db.QueryAsync<string>(
            $"SELECT id FROM {ElsieMigrationRunner.DefaultJournalTable}");
        Assert.Equal(["001_create_notes"], journal);
        Assert.Empty(await db.QueryAsync<string>("SELECT title FROM notes"));
        Assert.True(await TableExistsAsync(db, "notes"));

        var retry = await runner.RunAsync(migrations.Where(m => m.Id != "2_bad"));
        Assert.Equal(["3_seed"], retry.Applied);
        Assert.Equal(["001_create_notes"], retry.Skipped);
        Assert.Equal(["later"], await db.QueryAsync<string>("SELECT title FROM notes"));
    }

    [Fact]
    public async Task Custom_journal_table_duplicate_ids_and_invalid_table_name_are_handled()
    {
        await using var database = new SqliteTestDatabase();
        await using var db = database.CreateDb();
        var options = new ElsieMigrationOptions { JournalTable = "schema_migrations" };
        var runner = new ElsieMigrationRunner(db, options);

        var result = await runner.RunAsync(
            [new ElsieSqlMigration("1_init", "CREATE TABLE things (id INTEGER PRIMARY KEY)")]);

        Assert.Equal(["1_init"], result.Applied);
        Assert.Equal(["1_init"], await db.QueryAsync<string>("SELECT id FROM schema_migrations"));

        await Assert.ThrowsAsync<ArgumentException>(() => runner.RunAsync(
        [
            new ElsieSqlMigration("1_a", "SELECT 1"),
            new ElsieSqlMigration("1_a", "SELECT 2")
        ]));

        Assert.Throws<ArgumentException>(() => new ElsieMigrationRunner(
            db,
            new ElsieMigrationOptions { JournalTable = "bad table; DROP TABLE x" }));
    }
}
