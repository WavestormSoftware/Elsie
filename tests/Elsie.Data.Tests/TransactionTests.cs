using Elsie.Data;
using Xunit;

namespace Elsie.Data.Tests;

[Collection("Elsie.Data")]
public class TransactionTests
{
    private static async Task<List<string>> TitlesAsync(ElsieDb db) =>
        await db.QueryAsync<string>("SELECT title FROM notes ORDER BY id");

    private static Task CreateNotesAsync(ElsieDb db) =>
        db.ExecuteAsync("CREATE TABLE notes (id INTEGER PRIMARY KEY, title TEXT NOT NULL)");

    private static Task InsertAsync(ElsieDb db, int id, string title) =>
        db.ExecuteAsync("INSERT INTO notes (id, title) VALUES (@id, @title)", new { id, title });

    [Fact]
    public async Task Transaction_commits_on_success_and_rolls_back_on_exception()
    {
        await using var database = new SqliteTestDatabase();
        await using var db = database.CreateDb();
        await CreateNotesAsync(db);

        await db.TransactionAsync(async ct =>
        {
            await InsertAsync(db, 1, "one");
            await InsertAsync(db, 2, "two");
            ct.ThrowIfCancellationRequested();
        });
        Assert.Equal(["one", "two"], await TitlesAsync(db));

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            db.TransactionAsync(async _ =>
            {
                await InsertAsync(db, 3, "three");
                throw new InvalidOperationException("boom");
            }));
        Assert.Equal(["one", "two"], await TitlesAsync(db));

        var value = await db.TransactionAsync(async _ =>
        {
            await InsertAsync(db, 4, "four");
            return 42;
        });
        Assert.Equal(42, value);
        Assert.Equal(["one", "two", "four"], await TitlesAsync(db));
    }

    [Fact]
    public async Task Explicit_transaction_scope_commits_and_disposing_uncommitted_scope_rolls_back()
    {
        await using var database = new SqliteTestDatabase();
        await using var db = database.CreateDb();
        await CreateNotesAsync(db);

        await using (var scope = await db.BeginTransactionAsync())
        {
            Assert.False(scope.IsSavepoint);
            Assert.NotNull(db.CurrentTransaction);
            await InsertAsync(db, 1, "committed");
            await scope.CommitAsync();
            Assert.True(scope.IsCompleted);
        }

        Assert.Null(db.CurrentTransaction);
        await using (var scope = await db.BeginTransactionAsync())
        {
            await InsertAsync(db, 2, "rolled-back");
        }

        Assert.Null(db.CurrentTransaction);
        Assert.Equal(["committed"], await TitlesAsync(db));
        Assert.Equal(0L, await db.ExecuteScalarAsync<long>("SELECT COUNT(*) FROM notes WHERE id = 2"));
    }

    [Fact]
    public async Task Nested_transaction_scopes_use_savepoints_for_rollback_and_release()
    {
        await using var database = new SqliteTestDatabase();
        await using var db = database.CreateDb();
        await CreateNotesAsync(db);

        await using (var outer = await db.BeginTransactionAsync())
        {
            await InsertAsync(db, 1, "outer");
            await using (var inner = await db.BeginTransactionAsync())
            {
                Assert.True(inner.IsSavepoint);
                Assert.Same(db.CurrentTransaction, outer.Transaction);
                await InsertAsync(db, 2, "inner-rolled-back");
                await inner.RollbackAsync();
            }

            await using (var inner = await db.BeginTransactionAsync())
            {
                Assert.True(inner.IsSavepoint);
                await InsertAsync(db, 3, "inner-committed");
                await inner.CommitAsync();
            }

            await InsertAsync(db, 4, "after");
            await outer.CommitAsync();
        }

        Assert.Equal(["outer", "inner-committed", "after"], await TitlesAsync(db));
    }

    [Fact]
    public async Task Nested_transaction_exception_rolls_back_only_the_savepoint()
    {
        await using var database = new SqliteTestDatabase();
        await using var db = database.CreateDb();
        await CreateNotesAsync(db);

        await using (var outer = await db.BeginTransactionAsync())
        {
            await InsertAsync(db, 1, "outer");

            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                db.TransactionAsync(async _ =>
                {
                    await InsertAsync(db, 2, "nested-failed");
                    throw new InvalidOperationException("nested boom");
                }));

            await InsertAsync(db, 3, "after");
            await outer.CommitAsync();
        }

        Assert.Equal(["outer", "after"], await TitlesAsync(db));
    }

    [Fact]
    public async Task Disposing_the_db_scope_rolls_back_an_open_transaction()
    {
        await using var database = new SqliteTestDatabase();
        await using (var db = database.CreateDb())
        {
            await CreateNotesAsync(db);
            _ = await db.BeginTransactionAsync();
            await InsertAsync(db, 1, "uncommitted");
        }

        await using var verify = database.CreateDb();
        Assert.Empty(await TitlesAsync(verify));
    }
}
