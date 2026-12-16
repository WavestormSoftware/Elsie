using Elsie;
using Elsie.Data;
using Elsie.Data.Sqlite;
using Elsie.Web;
using Microsoft.Extensions.DependencyInjection;

// Small data sample: SQLite with plain ADO.NET helpers and migrations.
//
//   GET  /notes              list notes
//   POST /notes?title=Hello  insert a note
//   POST /notes/seed         insert two notes in one transaction
//
// The database file is created next to the app (elsie-sample-data.db).

var dbPath = Path.Combine(Directory.GetCurrentDirectory(), "elsie-sample-data.db");
var connectionString = $"Data Source={dbPath}";

// Apply migrations once at startup with the same library API the app uses.
var startupOptions = new ElsieDataOptions().UseSqlite(connectionString);
await using (var db = new ElsieDb(new ElsieDbConnectionFactory(startupOptions), startupOptions))
{
    var runner = new ElsieMigrationRunner(db);
    await runner.RunAsync(
    [
        new ElsieSqlMigration(
            "001_create_notes",
            "CREATE TABLE notes (id INTEGER PRIMARY KEY AUTOINCREMENT, title TEXT NOT NULL)")
    ]);
}

ElsieApp.Create(args)
    .QuietConsole(false)
    .Configure(o => o.ScanEntryAssembly = false)
    .Module<NotesModule>()
    .Services(s => s.AddElsieDataSqlite(connectionString))
    .Run();

public sealed class Note
{
    public int Id { get; set; }

    public string Title { get; set; } = string.Empty;
}

public sealed class NotesModule : ElsieModule
{
    public NotesModule()
    {
        Get("/notes", async (ctx, ct) =>
        {
            var notes = await ctx.Db().QueryAsync<Note>(
                "SELECT id, title FROM notes ORDER BY id",
                ct);
            return ElsieResult.Json(notes);
        });

        Post("/notes", async (ctx, ct) =>
        {
            var title = ctx.Request.GetQuery("title") ?? "untitled";
            var db = ctx.Db();
            await db.ExecuteAsync(
                "INSERT INTO notes (title) VALUES (@title)",
                new { title },
                ct);
            var id = await db.ExecuteScalarAsync<long>("SELECT last_insert_rowid()", ct);
            return ElsieResult.Json(new Note { Id = (int)id, Title = title });
        });

        Post("/notes/seed", async (ctx, ct) =>
        {
            var db = ctx.Db();
            await db.TransactionAsync(
                async transactionToken =>
                {
                    await db.ExecuteAsync(
                        "INSERT INTO notes (title) VALUES (@title)",
                        new { title = "first note" },
                        transactionToken);
                    await db.ExecuteAsync(
                        "INSERT INTO notes (title) VALUES (@title)",
                        new { title = "second note" },
                        transactionToken);
                },
                ct);
            return ElsieResult.Text("seeded");
        });
    }
}
