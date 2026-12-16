# Data and migrations

`Elsie.Data` is a small ADO.NET helper layer (no ORM, no change tracking, no LINQ translation). `Elsie.Data.Sqlite` adds SQLite for local development and tests.

```bash
dotnet add package Elsie.Data
dotnet add package Elsie.Data.Sqlite
```

## Complete app

```csharp
using Elsie;
using Elsie.Data;
using Elsie.Data.Sqlite;
using Elsie.Web;
using Microsoft.Extensions.DependencyInjection;

const string ConnectionString = "Data Source=notes.db";

var startupOptions = new ElsieDataOptions().UseSqlite(ConnectionString);
await using (var migrationDb = new ElsieDb(new ElsieDbConnectionFactory(startupOptions), startupOptions))
{
    var result = await new ElsieMigrationRunner(migrationDb).RunAsync(
    [
        new ElsieSqlMigration(
            "001_create_notes",
            "CREATE TABLE notes (id INTEGER PRIMARY KEY AUTOINCREMENT, title TEXT NOT NULL, created_at TEXT NOT NULL)"),
    ]);

    Console.WriteLine($"Migrations applied: {result.Applied.Count}");
}

ElsieApp.Create(args)
    .Configure(o => o.ScanEntryAssembly = false)
    .Services(s => s.AddElsieDataSqlite(ConnectionString, o =>
    {
        o.CommandTimeout = TimeSpan.FromSeconds(15);
        o.HideParameterValues = true; // keep values out of exception text
    }))
    .Module<NotesModule>()
    .Run();

public sealed record Note(long Id, string Title, DateTimeOffset CreatedAt);

public sealed class NotesModule : ElsieModule
{
    public NotesModule()
    {
        Get("/notes", async (ElsieContext ctx, CancellationToken ct) =>
            ElsieResults.Ok(await ctx.Db().QueryAsync<Note>(
                "SELECT id, title, created_at FROM notes ORDER BY id", ct)));

        Get("/notes/{id:long}", async (long id, ElsieContext ctx, CancellationToken ct) =>
        {
            var note = await ctx.Db().QueryFirstAsync<Note>(
                "SELECT id, title, created_at FROM notes WHERE id = @id",
                new { id },
                ct);
            return note is null
                ? ElsieResults.Problem(404, "Not Found", "Note not found.")
                : ElsieResults.Ok(note);
        });

        Post("/notes", async (string title, ElsieContext ctx, CancellationToken ct) =>
        {
            if (string.IsNullOrWhiteSpace(title))
            {
                return ElsieResults.Problem(400, "Bad Request", "title is required.");
            }

            var createdAt = DateTimeOffset.UtcNow;
            var db = ctx.Db();
            await db.ExecuteAsync(
                "INSERT INTO notes (title, created_at) VALUES (@title, @created_at)",
                new { title, created_at = createdAt },
                ct);
            var id = await db.ExecuteScalarAsync<long>("SELECT last_insert_rowid()", ct);
            return ElsieResults.Created(new Note(id, title, createdAt), $"/notes/{id}");
        });
    }
}
```

## Transactions

Use the `ElsieDb` transaction APIs so commits and rollbacks are automatic (prefer them over manual `BeginTransaction`):

```csharp
Post("/notes/seed", async (ElsieContext ctx, CancellationToken ct) =>
{
    var db = ctx.Db();
    await db.TransactionAsync(async token =>
    {
        await db.ExecuteAsync(
            "INSERT INTO notes (title, created_at) VALUES (@title, @created_at)",
            new { title = "First", created_at = DateTimeOffset.UtcNow },
            token);
        await db.ExecuteAsync(
            "INSERT INTO notes (title, created_at) VALUES (@title, @created_at)",
            new { title = "Second", created_at = DateTimeOffset.UtcNow },
            token);
    }, ct);
    return ElsieResults.NoContent();
});
```

If the transaction delegate throws, Elsie rolls back and rethrows. Verify the exact transaction method names against the installed package XML docs or the `elsie_get_api` MCP tool before relying on overloads.

## Mapping and parameters

- Always use parameter placeholders (`@name`) with anonymous objects or parameter dictionaries. Never concatenate input into SQL.
- `QueryAsync<T>` materializes rows to records/classes by matching column names (snake_case maps to PascalCase properties such as `created_at` -> `CreatedAt`).
- `QueryFirstAsync<T>` returns `null`/default when no row exists.
- `ExecuteAsync` returns affected rows; `ExecuteScalarAsync<T>` returns a single value.
- Provider registration: `AddElsieDataSqlite(...)` for SQLite; `ElsieDataOptions.UseSqlite(...)` creates the options for `ElsieDbConnectionFactory`.
- Migrations are versioned `ElsieSqlMigration` entries passed to `ElsieMigrationRunner.RunAsync`.

## Rules

- No Entity Framework unless the project already uses it; do not add ASP.NET data packages.
- Run migrations once per deployment; do not start concurrent migration runners.
- Pass `CancellationToken` from the handler into database calls.
- Keep connection strings in configuration/secrets, not source control.
