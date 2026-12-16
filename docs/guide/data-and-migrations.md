# Data and migrations

## What you will learn

- Register `Elsie.Data` with SQLite or another ADO.NET provider.
- Write parameterized queries and map rows to records.
- Use transactions with automatic commit or rollback.
- Run versioned SQL migrations at startup.

## Packages

`Elsie.Data` is a small ADO.NET helper layer: no ORM, no change tracking, no LINQ translation.
The SQLite package adds `Microsoft.Data.Sqlite` for local development and tests.

```bash
dotnet add package Elsie.Data
dotnet add package Elsie.Data.Sqlite
```

## A complete notes app

The app creates `notes.db` on first run, applies migration `001_create_notes`, then serves a small
JSON API. Add `Elsie.Data` and `Elsie.Data.Sqlite` to the project before running it.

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
        {
            var notes = await ctx.Db().QueryAsync<Note>(
                "SELECT id, title, created_at FROM notes ORDER BY id",
                ct);
            return ElsieResults.Ok(notes);
        });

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

        Post("/notes/seed", async (ElsieContext ctx, CancellationToken ct) =>
        {
            var db = ctx.Db();
            await db.TransactionAsync(async token =>
            {
                await db.ExecuteAsync(
                    "INSERT INTO notes (title, created_at) VALUES (@title, @created_at)",
                    new { title = "first", created_at = DateTimeOffset.UtcNow },
                    token);
                await db.ExecuteAsync(
                    "INSERT INTO notes (title, created_at) VALUES (@title, @created_at)",
                    new { title = "second", created_at = DateTimeOffset.UtcNow },
                    token);
            }, ct);

            return ElsieResults.Created();
        });
    }
}
```

Test it:

```bash
curl -s -X POST 'http://127.0.0.1:5000/notes?title=Hello'
curl -s http://127.0.0.1:5000/notes
curl -s -X POST http://127.0.0.1:5000/notes/seed
curl -s http://127.0.0.1:5000/notes
```

`ctx.Db()` resolves the request-scoped `IElsieDb`; one connection is opened lazily and reused for
the request. `AddElsieDataSqlite` also accepts an `IConfiguration` and connection string name
(for example `s.AddElsieDataSqlite(configuration, "Default")`).

## Queries and mapping

Placeholders are named with `@name`. Pass parameters as an object, dictionary, or `(name, value)`
pairs; `null` binds as `DBNull.Value`. The main query helpers are:

| Helper | Result |
|--------|--------|
| `QueryAsync<T>` | List of mapped rows |
| `QueryFirstAsync<T>` | First row or `null`/default |
| `QuerySingleAsync<T>` | Exactly one row (throws `ElsieDataException` on zero) |
| `QuerySingleOrDefaultAsync<T>` | Zero or one row (throws on more than one) |
| `ExecuteAsync` | Affected row count |
| `ExecuteScalarAsync<T>` | First column of the first row, or null |

Rows map to records or classes by column name, to positional value tuples by column order, or to
scalars. `NULL` maps to `null` for reference and nullable value types; a `NULL` into a non-nullable
value member throws `ElsieDataMappingException` instead of silently producing `0`.

Provider failures and command timeouts are wrapped in `ElsieDbCommandException`, which exposes
`CommandText`, `IsTimeout`, `CommandTimeout`, and `ProviderException` for logging. With
`HideParameterValues = true`, parameter values are replaced by `***` in exception text.

Other providers use the same API with a provider factory:

```csharp
using Elsie.Data;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

var connectionString = Environment.GetEnvironmentVariable("DATABASE_URL")
    ?? throw new InvalidOperationException("DATABASE_URL is required.");

ElsieApp.Create(args)
    .Services(s => s.AddElsieData(new ElsieDataOptions
    {
        ConnectionString = connectionString,
        ProviderFactory = NpgsqlFactory.Instance,
        CommandTimeout = TimeSpan.FromSeconds(15),
        HideParameterValues = true,
    }))
    .Module<NotesModule>()
    .Run();
```

## Transactions

`TransactionAsync(Func<CancellationToken, Task>)` commits when the action completes and rolls back
on an exception. The value-returning overload returns the action's result. Commands on the same
`IElsieDb` scope automatically join the active transaction.

For explicit control use `await using var tx = await db.BeginTransactionAsync(ct);` and call
`await tx.CommitAsync(ct)`. Disposing without committing rolls back. Nested
`BeginTransactionAsync` calls use provider savepoints; if the provider does not support savepoints,
the nested call throws `ElsieDataException`.

Transactions are per scope. Keep one scope per unit of work and do not share `IElsieDb` across
scopes.

## Migrations

`ElsieMigrationRunner` runs an ordered list of migrations at startup or deploy time. A migration is
`ElsieSqlMigration(id, sql)` or a class deriving from `ElsieMigration` that overrides `UpAsync`.

- Ids are sorted numerically when they start with digits (`2_...` before `10_...`), with ordinal
  ordering as tie-breaker. Duplicate ids throw `ArgumentException`.
- Applied ids are recorded in `__elsie_migrations` by default. Change the journal table with
  `new ElsieMigrationRunner(db, new ElsieMigrationOptions { JournalTable = "schema_migrations" })`.
- Each pending migration runs in its own transaction together with the journal insert. If one
  fails, that migration rolls back and later migrations do not run.
- Re-running is idempotent: already applied ids are skipped.
- `runner.DryRunAsync(migrations)` lists pending ids without applying anything.
- There is no CLI migration tool and no cross-process lock. Run migrations once during deploy or
  startup, not concurrently from every instance.

For a custom migration:

```csharp
public sealed class SeedNotesMigration(string id) : ElsieMigration(id)
{
    public override async Task UpAsync(IElsieDb db, CancellationToken cancellationToken = default)
    {
        await db.ExecuteAsync(
            "INSERT INTO notes (title, created_at) VALUES (@title, @created_at)",
            new { title = "seed", created_at = DateTimeOffset.UtcNow },
            cancellationToken);
    }
}
```

SQLite `Data Source=:memory:` creates a new empty database for every connection. Use a temp file
or a shared-cache connection string when the app opens multiple connections.

## Next

Continue to [Caching](caching.md). Reference pages: [data.md](../data.md) and the
[Elsie.Sample.Data](../../samples/Elsie.Sample.Data/Program.cs) sample.
