# Data layer (`Elsie.Data`)

`Elsie.Data` is a small, honest ADO.NET helper layer. It works with any provider
(Npgsql, Microsoft.Data.SqlClient, MySqlConnector, Microsoft.Data.Sqlite) and has no ORM:
no change tracking, no lazy loading and no LINQ translation.

Packages:

- **`Elsie.Data`**: connection factory, scoped `IElsieDb`, query/execute helpers, mapping,
  transactions/savepoints and the migration runner. No provider dependency.
- **`Elsie.Data.Sqlite`**: SQLite registration for local development and tests. Only this
  package references `Microsoft.Data.Sqlite`.

## Setup

```csharp
using Elsie.Data;
using Elsie.Data.Sqlite;
using Elsie.Web;
using Microsoft.Extensions.DependencyInjection;

ElsieApp.Create(args)
    .Services(s =>
    {
        // SQLite connection string directly:
        s.AddElsieDataSqlite("Data Source=app.db", o =>
        {
            o.CommandTimeout = TimeSpan.FromSeconds(15);
        });

        // Or from configuration (ConnectionStrings:Default) with any provider factory:
        // s.AddElsieData(configuration, "Default", NpgsqlFactory.Instance);
        // s.AddElsieData(configuration, "Default", SqlClientFactory.Instance);
        // s.AddElsieData(configuration, "Default", MySqlConnectorFactory.Instance);
        // s.AddElsieData(configuration, "Default", SqliteFactory.Instance);

        // Or configure manually:
        // s.AddElsieData(o =>
        // {
        //     o.ProviderFactory = NpgsqlFactory.Instance;
        //     o.ConnectionString = configuration.GetConnectionString("Default");
        //     o.ColumnPrefix = "p_";
        //     o.HideParameterValues = true;
        // });

        // Optional for SQLite from configuration:
        // s.AddElsieDataSqlite(configuration, "Default");
    });
```

The registration creates:

- `IElsieDbConnectionFactory` (singleton) from `ElsieDataOptions`. It uses
  `ConnectionFactory` when set, otherwise `ProviderFactory` + `ConnectionString`.
- `ElsieDb` / `IElsieDb` (scoped). One connection is opened lazily and kept per request/scope.
  Resolve it with `ctx.Db()` in a handler or inject `IElsieDb` into a scoped service.

### Per-request or per-scope connection

The normal path is the lazy factory connection. To supply an existing connection for a scope
(for example a test connection or a connection owned by a caller), call `UseConnection`:

```csharp
db.UseConnection(existingConnection, disposeOnScopeEnd: false);
```

- The connection is used by every command in that scope.
- `disposeOnScopeEnd` defaults to `false`: the caller keeps ownership. Set `true` to dispose it
  when the scope ends.
- `UseConnection` throws `InvalidOperationException` while a transaction is active.

## Queries and parameters

```csharp
await using var host = ElsieInMemoryHost.Create(s =>
{
    s.AddElsieDataSqlite("Data Source=notes.db");
    s.AddElsieModule<NotesModule>();
});

public sealed record Note(int Id, string Title, DateTime CreatedAt);

public sealed class NotesModule : ElsieModule
{
    public NotesModule()
    {
        Get("/notes", async (ctx, ct) =>
        {
            var db = ctx.Db();
            var notes = await db.QueryAsync<Note>(
                "SELECT id, title, created_at FROM notes ORDER BY id",
                ct);
            return ElsieResult.Json(notes);
        });
    }
}
```

All helpers are async, accept a `CancellationToken`, and take either a parameter object
(anonymous object, class, dictionary) or `(name, value)` params:

```csharp
// ExecuteAsync returns the affected row count.
var affected = await db.ExecuteAsync(
    "UPDATE notes SET title = @title WHERE id = @id",
    new { id = 42, title = "Updated" },
    ct);

// params-style pairs (also dictionary keys like "@id" work).
await db.ExecuteAsync(
    "INSERT INTO notes (title, created_at) VALUES (@title, @created_at)",
    ("title", "Hello"),
    ("created_at", DateTime.UtcNow));

// Scalar: first column of the first row; null when absent or NULL (for nullable/ref T).
var count = await db.ExecuteScalarAsync<long>("SELECT COUNT(*) FROM notes", ct);
var maybe = await db.ExecuteScalarAsync<int?>("SELECT NULL", ct);

// List of rows.
List<Note> all = await db.QueryAsync<Note>("SELECT id, title, created_at FROM notes", ct);

// First row; returns null/default when the query returns no rows.
Note? first = await db.QueryFirstAsync<Note>(
    "SELECT id, title, created_at FROM notes WHERE id = @id",
    new { id = 42 });

// Exactly one row: throws when there are zero rows or more than one.
Note single = (await db.QuerySingleAsync<Note>(
    "SELECT id, title, created_at FROM notes WHERE id = @id",
    new { id = 42 }))!;

// At most one row: null when empty, still throws when more than one.
Note? orNull = await db.QuerySingleOrDefaultAsync<Note>(
    "SELECT id, title, created_at FROM notes WHERE id = @id",
    new { id = -1 });
```

Rules:

- SQL placeholders use `@name`. Parameter names from objects/dictionaries/tuples are normalized
  with one leading `@`, `:`, or `$` stripped and bound as `@name`.
- `null` parameter values bind as `DBNull.Value`.
- `QueryFirstAsync<T>` returns `null` (or default for non-nullable value types) when no row is
  returned.
- `QuerySingleAsync<T>` throws `ElsieDataException` for zero rows.
- `QuerySingleOrDefaultAsync<T>` returns `null`/default for zero rows.
- Both single-row methods throw `ElsieDataMultipleRowsException` when more than one row is
  returned (they read at most two rows).
- Raw connection extensions (`connection.QueryAsync<T>(...)`, `connection.ExecuteAsync(...)`,
  etc.) use default options, auto-open the connection if needed and close it again afterwards.
  They also accept `transaction`, `timeout` and `cancellationToken` arguments.

### Mapping

`QueryAsync<T>`, `QueryFirstAsync<T>`, `QuerySingleAsync<T>` and `QuerySingleOrDefaultAsync<T>`
support:

- **Records and classes** by column name. Constructors are matched by parameter name; a
  parameterless constructor with writable properties/fields is also supported. Remaining
  columns are assigned to writable members.
- **Positional value tuples** (`(int Id, string Title)`) by column order. The column count must
  match the tuple arity.
- **Scalar values** (`int`, `string`, `decimal`, `DateTime`, `Guid`, `byte[]`, nullable and enum
  types, ...) when the query returns exactly one column.

Name matching:

- Ignores case.
- Ignores underscores: `created_at` matches `CreatedAt` and `createdAt`.
- Optionally strips `ElsieDataOptions.ColumnPrefix` before matching. For example with
  `ColumnPrefix = "p_"`, column `p_title` matches `Title`. Columns without the prefix are still
  matched normally. Configure a different prefix per query scope if you join tables with
  different prefixes.

Mapping metadata and row plans are cached per target type, prefix and column set. Repeated
queries do not rebuild reflection metadata.

If a column cannot be mapped, `ElsieDataMappingException` names the column, the target type and
the available members. A `NULL` database value maps to `null` for reference types and nullable
value types; for a non-nullable value target it throws `ElsieDataMappingException` instead of
silently using `0` or `false`.

Dates and decimals are converted with invariant culture. Providers that return decimal/date
values as strings (for example SQLite `TEXT` columns) are parsed; use the provider's natural
column types when you can.

## Statement timeouts and errors

`ElsieDataOptions.CommandTimeout` defaults to **30 seconds**. Set `Timeout.InfiniteTimeSpan` to
disable the timeout. Raw `DbConnection` extensions also accept a per-call `timeout` argument.

Every provider failure and timeout is wrapped in `ElsieDbCommandException`:

```csharp
try
{
    await db.ExecuteAsync(
        "INSERT INTO missing_table (id, secret) VALUES (@id, @secret)",
        new { id = 7, secret = "s3cret" });
}
catch (ElsieDbCommandException ex)
{
    Console.WriteLine(ex.CommandText);       // full SQL text
    Console.WriteLine(ex.Parameters["id"]);  // 7 (or *** when hidden)
    Console.WriteLine(ex.IsTimeout);         // true on statement timeout
    Console.WriteLine(ex.CommandTimeout);    // configured effective timeout
    Console.WriteLine(ex.ProviderException); // underlying DbException, if any
}
```

- The timeout sets `DbCommand.CommandTimeout` and also cancels the command token after the exact
  configured duration so operations do not hang.
- Caller cancellation throws `OperationCanceledException`; it is not wrapped as a timeout.
- Set `ElsieDataOptions.HideParameterValues = true` to replace every value in both the exception
  message and `ElsieDbCommandException.Parameters` with `"***"`. Parameter names and command text
  stay visible.
- Mapping failures throw `ElsieDataMappingException` directly (not wrapped in
  `ElsieDbCommandException`).

## Transactions and savepoints

Use `TransactionAsync` for a scope that commits on success and rolls back on exception:

```csharp
await db.TransactionAsync(async ct =>
{
    await db.ExecuteAsync(
        "INSERT INTO notes (title, created_at) VALUES (@title, @created_at)",
        new { title = "first", created_at = DateTime.UtcNow },
        ct);
    await db.ExecuteAsync(
        "INSERT INTO notes (title, created_at) VALUES (@title, @created_at)",
        new { title = "second", created_at = DateTime.UtcNow },
        ct);
}, ct);

var newId = await db.TransactionAsync(async ct =>
{
    await db.ExecuteAsync("UPDATE notes SET title = @title WHERE id = @id", new { id = 1, title = "x" }, ct);
    return await db.ExecuteScalarAsync<long>("SELECT last_insert_rowid()", ct);
}, ct);
```

Commands on the same scope automatically use the active transaction. For explicit control use
`BeginTransactionAsync`:

```csharp
await using var scope = await db.BeginTransactionAsync(ct);
await db.ExecuteAsync("INSERT INTO notes (title, created_at) VALUES (@title, @created_at)",
    new { title = "inside", created_at = DateTime.UtcNow }, ct);
await scope.CommitAsync(ct); // disposing without CommitAsync rolls back
```

Nested `BeginTransactionAsync` calls create a provider savepoint:

```csharp
await using var outer = await db.BeginTransactionAsync(ct);
await db.ExecuteAsync("INSERT INTO notes (title, created_at) VALUES ('outer', @at)",
    new { at = DateTime.UtcNow }, ct);

await using (var inner = await db.BeginTransactionAsync(ct))
{
    // inner.IsSavepoint == true
    await db.ExecuteAsync("INSERT INTO notes (title, created_at) VALUES ('inner', @at)",
        new { at = DateTime.UtcNow }, ct);
    await inner.RollbackAsync(ct); // rolls back only the inner work
}

await outer.CommitAsync(ct);
```

- Nested commit releases the savepoint; nested rollback rolls back to the savepoint.
- A nested scope disposed without `CommitAsync` rolls back to its savepoint.
- If the provider does not support savepoints, nested `BeginTransactionAsync` throws
  `ElsieDataException` with the provider exception as `InnerException`.
- Disposing `ElsieDb`/the DI scope rolls back an uncommitted transaction.
- Transactions are not shared across scopes; keep one scope per unit of work.

## Migrations

Migrations are SQL strings or classes with an id. The runner is library-only (no CLI yet):

```csharp
using Elsie.Data;

await using var db = ...; // scoped IElsieDb or new ElsieDb(factory, options)
var runner = new ElsieMigrationRunner(db);

var result = await runner.RunAsync(
[
    new ElsieSqlMigration(
        "001_create_notes",
        "CREATE TABLE notes (id INTEGER PRIMARY KEY AUTOINCREMENT, title TEXT NOT NULL, created_at TEXT NOT NULL)"),
    new SeedNotesMigration("2_seed_notes"),
    new ElsieSqlMigration(
        "010_add_index",
        "CREATE INDEX idx_notes_title ON notes(title)")
]);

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

Behavior:

- **Order**: ids are sorted in numeric order when they start with digits (`2_...` before
  `10_...`), with an ordinal comparison as the tie-breaker. Duplicate ids throw
  `ArgumentException`.
- **Journal**: applied ids are recorded in `__elsie_migrations` by default
  (`id VARCHAR(255) PRIMARY KEY, applied_at VARCHAR(40) NOT NULL`). Change it with
  `new ElsieMigrationOptions { JournalTable = "schema_migrations" }`; the name must be a plain
  SQL identifier (letters, digits, underscore).
- **Transactions**: each pending migration runs inside its own transaction together with its
  journal insert. If migration N fails, N is rolled back and not journaled; earlier migrations
  stay applied and later ones do not run.
- **Idempotent re-run**: ids already in the journal are skipped (`Skipped`), so running the same
  list again applies nothing.
- **Dry run**: `runner.DryRunAsync(migrations)` or `runner.RunAsync(migrations, dryRun: true)`
  reads the journal if it exists and returns the pending ids in order without creating tables,
  running migrations or writing the journal. If the journal table does not exist, it is treated
  as empty and not created.
- Result fields: `DryRun`, `Applied` (executed in this run), `Pending` (would run, dry run only),
  `Skipped` (already applied).

On a fresh database the runner creates the journal table on the first real run. The journal
lookup is provider-neutral (`SELECT id FROM <journal>`); if the select fails because the table is
missing, creation follows. Concurrent migration runners are not coordinated by this simple
library; run migrations once at deploy/startup.

SQLite note: `Data Source=:memory:` creates a new empty database for every connection. Use a
temp file or a shared-cache connection string when the app uses multiple connections; the sample
and tests use a temp file.

## Full example (SQLite)

See [samples/Elsie.Sample.Data](../samples/Elsie.Sample.Data/Program.cs) for a runnable app that:

1. applies a migration at startup (create table),
2. `GET /notes` queries rows into a `Note` class,
3. `POST /notes?title=Hello` inserts with parameters,
4. `POST /notes/seed` inserts two rows inside one transaction.

```csharp
using Elsie;
using Elsie.Data;
using Elsie.Data.Sqlite;
using Elsie.Web;

var connectionString = "Data Source=elsie-sample-data.db";

var startupOptions = new ElsieDataOptions().UseSqlite(connectionString);
await using (var db = new ElsieDb(new ElsieDbConnectionFactory(startupOptions), startupOptions))
{
    await new ElsieMigrationRunner(db).RunAsync(
    [
        new ElsieSqlMigration(
            "001_create_notes",
            "CREATE TABLE notes (id INTEGER PRIMARY KEY AUTOINCREMENT, title TEXT NOT NULL)")
    ]);
}

ElsieApp.Create(args)
    .Module<NotesModule>()
    .Services(s => s.AddElsieDataSqlite(connectionString))
    .Run();
```

## Limits

- No ORM: no identity map/change tracking, lazy loading, relationship loading or LINQ
  translation. Write SQL and map rows.
- No automatic retries, schema diffing or migration locking.
- Queries buffer all rows for `QueryAsync<T>`; use ADO.NET directly for streaming large results.
- Provider-specific behaviour (column types, placeholder syntax beyond `@name`, decimal/date
  representation) stays the provider's responsibility.

## See also

- [sessions.md](sessions.md)
- [caching.md](caching.md)
- [production.md](production.md)
- [samples/Elsie.Sample.Data](../samples/Elsie.Sample.Data/Program.cs)
