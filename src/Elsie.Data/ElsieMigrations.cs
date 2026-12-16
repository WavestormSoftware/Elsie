using System.Globalization;

namespace Elsie.Data;

/// <summary>A database migration with an id and an async up action.</summary>
public interface IElsieMigration
{
    /// <summary>Unique, ordered migration id (for example <c>001_create_notes</c>).</summary>
    string Id { get; }

    /// <summary>Apply the migration using the current transaction on <paramref name="db"/>.</summary>
    Task UpAsync(IElsieDb db, CancellationToken cancellationToken = default);
}

/// <summary>Base class for code migrations; the runner orders them by <see cref="Id"/>.</summary>
public abstract class ElsieMigration : IElsieMigration
{
    /// <summary>Initializes a new instance of the ElsieMigration class.</summary>
    protected ElsieMigration(string id)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        Id = id.Trim();
    }

    /// <inheritdoc />
    public string Id { get; }

    /// <inheritdoc />
    public abstract Task UpAsync(IElsieDb db, CancellationToken cancellationToken = default);
}

/// <summary>A migration backed by one SQL string.</summary>
public sealed class ElsieSqlMigration : IElsieMigration
{
    /// <summary>Initializes a new instance of the ElsieSqlMigration class.</summary>
    public ElsieSqlMigration(string id, string sql)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        ArgumentException.ThrowIfNullOrWhiteSpace(sql);
        Id = id.Trim();
        Sql = sql;
    }

    /// <inheritdoc />
    public string Id { get; }

    /// <summary>The SQL executed for this migration.</summary>
    public string Sql { get; }

    /// <inheritdoc />
    public Task UpAsync(IElsieDb db, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(db);
        return db.ExecuteAsync(Sql, cancellationToken);
    }
}

/// <summary>Options for <see cref="ElsieMigrationRunner"/>.</summary>
public sealed class ElsieMigrationOptions
{
    /// <summary>Migration journal table name (default <c>__elsie_migrations</c>).</summary>
    public string JournalTable { get; set; } = ElsieMigrationRunner.DefaultJournalTable;

    internal void Validate()
    {
        if (!ElsieMigrationRunner.IsValidIdentifier(JournalTable))
        {
            throw new ArgumentException(
                $"JournalTable '{JournalTable}' must be a plain SQL identifier (letters, digits, underscore).",
                nameof(JournalTable));
        }
    }
}

/// <summary>Outcome of a migration run or dry run.</summary>
public sealed class ElsieMigrationResult
{
    /// <summary>True when no migration or journal write was executed.</summary>
    public bool DryRun { get; init; }

    /// <summary>Migrations applied in this run (empty for a dry run).</summary>
    public IReadOnlyList<string> Applied { get; init; } = [];

    /// <summary>Migrations that would apply (dry run only).</summary>
    public IReadOnlyList<string> Pending { get; init; } = [];

    /// <summary>Migrations already recorded in the journal.</summary>
    public IReadOnlyList<string> Skipped { get; init; } = [];
}

/// <summary>
/// Small numbered migration runner: sorts by id (numeric-leading ids compare numerically),
/// skips ids already in the journal table, applies each pending migration in its own
/// transaction with the journal insert, supports dry run and is idempotent on re-run.
/// </summary>
public sealed class ElsieMigrationRunner
{
    /// <summary>Default journal table name.</summary>
    public const string DefaultJournalTable = "__elsie_migrations";

    private readonly IElsieDb _db;
    private readonly ElsieMigrationOptions _options;

    /// <summary>Initializes a new instance of the ElsieMigrationRunner class.</summary>
    public ElsieMigrationRunner(IElsieDb db, ElsieMigrationOptions? options = null)
    {
        _db = db ?? throw new ArgumentNullException(nameof(db));
        _options = options ?? new ElsieMigrationOptions();
        _options.Validate();
    }

    /// <summary>Run pending migrations (or plan them with <paramref name="dryRun"/> = true).</summary>
    public async Task<ElsieMigrationResult> RunAsync(
        IEnumerable<IElsieMigration> migrations,
        bool dryRun = false,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(migrations);
        var ordered = ValidateAndSort(migrations);
        var table = _options.JournalTable;
        var journal = await TryReadJournalAsync(table, cancellationToken).ConfigureAwait(false);

        var applied = new List<string>();
        var pending = new List<string>();
        var skipped = new List<string>();
        var appliedSet = new HashSet<string>(journal ?? [], StringComparer.Ordinal);

        if (dryRun)
        {
            foreach (var migration in ordered)
            {
                if (appliedSet.Contains(migration.Id))
                {
                    skipped.Add(migration.Id);
                }
                else
                {
                    pending.Add(migration.Id);
                }
            }

            return new ElsieMigrationResult
            {
                DryRun = true,
                Applied = applied,
                Pending = pending,
                Skipped = skipped
            };
        }

        if (journal is null)
        {
            await _db.ExecuteAsync(
                $"CREATE TABLE {table} (id VARCHAR(255) PRIMARY KEY, applied_at VARCHAR(40) NOT NULL)",
                cancellationToken).ConfigureAwait(false);
        }

        var insertSql = $"INSERT INTO {table} (id, applied_at) VALUES (@id, @applied_at)";
        foreach (var migration in ordered)
        {
            if (appliedSet.Contains(migration.Id))
            {
                skipped.Add(migration.Id);
                continue;
            }

            var appliedAt = DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture);
            await _db.TransactionAsync(
                async ct =>
                {
                    await migration.UpAsync(_db, ct).ConfigureAwait(false);
                    await _db.ExecuteAsync(
                        insertSql,
                        new { id = migration.Id, applied_at = appliedAt },
                        ct).ConfigureAwait(false);
                },
                cancellationToken).ConfigureAwait(false);
            applied.Add(migration.Id);
            appliedSet.Add(migration.Id);
        }

        return new ElsieMigrationResult
        {
            DryRun = false,
            Applied = applied,
            Pending = pending,
            Skipped = skipped
        };
    }

    /// <summary>List the migrations that would run without touching the database.</summary>
    public Task<ElsieMigrationResult> DryRunAsync(
        IEnumerable<IElsieMigration> migrations,
        CancellationToken cancellationToken = default) =>
        RunAsync(migrations, dryRun: true, cancellationToken);

    internal static bool IsValidIdentifier(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return false;
        }

        if (!char.IsLetter(name[0]) && name[0] != '_')
        {
            return false;
        }

        for (var i = 1; i < name.Length; i++)
        {
            if (!char.IsLetterOrDigit(name[i]) && name[i] != '_')
            {
                return false;
            }
        }

        return true;
    }

    private async Task<HashSet<string>?> TryReadJournalAsync(string table, CancellationToken cancellationToken)
    {
        try
        {
            var ids = await _db.QueryAsync<string>($"SELECT id FROM {table}", cancellationToken).ConfigureAwait(false);
            return new HashSet<string>(ids, StringComparer.Ordinal);
        }
        catch (ElsieDbCommandException)
        {
            // The journal table does not exist yet (or cannot be selected). The real run creates
            // it; dry run treats it as empty without writing anything.
            return null;
        }
    }

    private static List<IElsieMigration> ValidateAndSort(IEnumerable<IElsieMigration> migrations)
    {
        var ordered = new List<IElsieMigration>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var migration in migrations)
        {
            if (migration is null)
            {
                throw new ArgumentException("Migrations cannot contain null entries.", nameof(migrations));
            }

            ArgumentException.ThrowIfNullOrWhiteSpace(migration.Id);
            var id = migration.Id.Trim();
            if (!seen.Add(id))
            {
                throw new ArgumentException($"Duplicate migration id '{id}'.", nameof(migrations));
            }

            ordered.Add(migration);
        }

        ordered.Sort(static (left, right) => CompareIds(left.Id.Trim(), right.Id.Trim()));
        return ordered;
    }

    private static int CompareIds(string left, string right)
    {
        var leftParsed = SplitNumber(left);
        var rightParsed = SplitNumber(right);
        if (leftParsed.HasNumber && rightParsed.HasNumber && leftParsed.Number != rightParsed.Number)
        {
            return leftParsed.Number.CompareTo(rightParsed.Number);
        }

        var restCompare = string.CompareOrdinal(leftParsed.Remainder, rightParsed.Remainder);
        if (restCompare != 0)
        {
            return restCompare;
        }

        return string.CompareOrdinal(left, right);
    }

    private static (bool HasNumber, long Number, string Remainder) SplitNumber(string id)
    {
        var digits = 0;
        while (digits < id.Length && char.IsAsciiDigit(id[digits]))
        {
            digits++;
        }

        if (digits == 0 ||
            !long.TryParse(id.AsSpan(0, digits), NumberStyles.None, CultureInfo.InvariantCulture, out var number))
        {
            return (false, 0, id);
        }

        return (true, number, id[digits..]);
    }
}
