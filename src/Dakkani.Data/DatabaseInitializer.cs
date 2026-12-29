using Dakkani.Application.Abstractions;
using Microsoft.EntityFrameworkCore;

namespace Dakkani.Data;

public sealed class DatabaseInitializer : IDatabaseInitializer
{
    private readonly IDbContextFactory<DakkaniDbContext> _dbFactory;
    private readonly IAppPaths _appPaths;
    private readonly IErrorLogger _logger;

    public DatabaseInitializer(
        IDbContextFactory<DakkaniDbContext> dbFactory,
        IAppPaths appPaths,
        IErrorLogger logger)
    {
        _dbFactory = dbFactory;
        _appPaths = appPaths;
        _logger = logger;
    }

    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        _appPaths.EnsureDirectoriesExist();

        await using var db = await _dbFactory.CreateDbContextAsync(cancellationToken);
        await db.Database.EnsureCreatedAsync(cancellationToken);

        // Configure SQLite durability and power-loss safety settings.
        await db.Database.ExecuteSqlRawAsync("PRAGMA journal_mode = WAL;", cancellationToken);
        await db.Database.ExecuteSqlRawAsync("PRAGMA synchronous = FULL;", cancellationToken);
        await db.Database.ExecuteSqlRawAsync("PRAGMA foreign_keys = ON;", cancellationToken);
        await db.Database.ExecuteSqlRawAsync("PRAGMA busy_timeout = 5000;", cancellationToken);

        // Maintain an internal schema version marker for safe incremental upgrades.
        await db.Database.ExecuteSqlRawAsync(
            """
            CREATE TABLE IF NOT EXISTS __DakkaniSchemaInfo (
                Version INTEGER PRIMARY KEY,
                Description TEXT NOT NULL,
                AppliedAtUtc TEXT NOT NULL
            );
            """, cancellationToken);

        await db.Database.ExecuteSqlRawAsync(
            """
            INSERT OR IGNORE INTO __DakkaniSchemaInfo (Version, Description, AppliedAtUtc)
            VALUES (1, 'Phase 1 Initial Commercial Multi-Store Schema', datetime('now'));
            """, cancellationToken);

        var ok = await VerifyIntegrityAsync(cancellationToken);
        if (!ok)
        {
            _logger.LogError("SQLite integrity check failed on startup.", context: nameof(DatabaseInitializer));
            throw new InvalidOperationException("فشل فحص سلامة قاعدة البيانات. يُرجى استعادة نسخة احتياطية سليمة.");
        }

        _logger.LogInfo($"Database initialized at {_appPaths.DatabaseFilePath}", nameof(DatabaseInitializer));
    }

    public async Task<bool> VerifyIntegrityAsync(CancellationToken cancellationToken = default)
    {
        await using var db = await _dbFactory.CreateDbContextAsync(cancellationToken);
        await db.Database.OpenConnectionAsync(cancellationToken);
        try
        {
            await using var cmd = db.Database.GetDbConnection().CreateCommand();
            cmd.CommandText = "PRAGMA integrity_check;";
            var result = (await cmd.ExecuteScalarAsync(cancellationToken))?.ToString();
            return string.Equals(result, "ok", StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            await db.Database.CloseConnectionAsync();
        }
    }
}
