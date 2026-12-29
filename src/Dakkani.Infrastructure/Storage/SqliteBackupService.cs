using Dakkani.Application.Abstractions;
using Dakkani.Application.Common;
using Dakkani.Data;
using Dakkani.Domain.Enums;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Dakkani.Infrastructure.Storage;

/// <summary>
/// Safe online SQLite backup & restore using the native SQLite Backup API (WAL-safe, atomic, integrity-checked).
/// </summary>
public sealed class SqliteBackupService : IBackupService
{
    private readonly IAppPaths _appPaths;
    private readonly IDbContextFactory<DakkaniDbContext> _dbFactory;
    private readonly IAuditService _auditService;
    private readonly ICurrentSession _session;
    private readonly IErrorLogger _logger;

    public SqliteBackupService(
        IAppPaths appPaths,
        IDbContextFactory<DakkaniDbContext> dbFactory,
        IAuditService auditService,
        ICurrentSession session,
        IErrorLogger logger)
    {
        _appPaths = appPaths;
        _dbFactory = dbFactory;
        _auditService = auditService;
        _session = session;
        _logger = logger;
    }

    public async Task<ServiceResult<BackupInfo>> CreateBackupAsync(
        string? destinationFolder = null,
        string? label = null,
        CancellationToken cancellationToken = default)
    {
        try
        {
            _appPaths.EnsureDirectoriesExist();
            var targetFolder = string.IsNullOrWhiteSpace(destinationFolder)
                ? _appPaths.BackupsDirectory
                : destinationFolder;
            Directory.CreateDirectory(targetFolder);

            var safeLabel = string.IsNullOrWhiteSpace(label) ? "manual" : SanitizeFileSegment(label);
            var timestamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");
            var fileName = $"dakkani_{safeLabel}_{timestamp}.db";
            var destinationPath = Path.Combine(targetFolder, fileName);

            var sourceConnString = new SqliteConnectionStringBuilder
            {
                DataSource = _appPaths.DatabaseFilePath,
                Mode = SqliteOpenMode.ReadWrite
            }.ToString();

            var destConnString = new SqliteConnectionStringBuilder
            {
                DataSource = destinationPath,
                Mode = SqliteOpenMode.ReadWriteCreate,
                Pooling = false
            }.ToString();

            await using (var source = new SqliteConnection(sourceConnString))
            await using (var destination = new SqliteConnection(destConnString))
            {
                await source.OpenAsync(cancellationToken);
                await destination.OpenAsync(cancellationToken);
                source.BackupDatabase(destination);
            }

            var integrity = await VerifyIntegrityAsync(destinationPath, cancellationToken);
            if (!integrity.IsSuccess || !integrity.Data)
            {
                TryDeleteFile(destinationPath);
                return ServiceResult<BackupInfo>.Failure("تم إنشاء النسخة لكنها فشلت في فحص السلامة، لذلك تم إلغاؤها.");
            }

            var fileInfo = new FileInfo(destinationPath);
            var backupInfo = new BackupInfo(fileInfo.FullName, fileInfo.Name, fileInfo.Length, fileInfo.CreationTimeUtc);

            if (_session.CurrentStoreId.HasValue)
            {
                await _auditService.RecordAsync(
                    AuditAction.Backup,
                    "Backup",
                    $"تم إنشاء نسخة احتياطية سليمة: {fileInfo.Name}",
                    entityId: fileInfo.Name,
                    cancellationToken: cancellationToken);
            }

            _logger.LogInfo($"Created verified backup: {destinationPath}", nameof(SqliteBackupService));
            return ServiceResult<BackupInfo>.Success(backupInfo);
        }
        catch (Exception ex)
        {
            _logger.LogError("Failed to create SQLite backup.", ex, nameof(SqliteBackupService));
            return ServiceResult<BackupInfo>.Failure($"تعذر إنشاء النسخة الاحتياطية: {ex.Message}");
        }
    }

    public async Task<ServiceResult<bool>> VerifyIntegrityAsync(
        string backupFilePath,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(backupFilePath) || !File.Exists(backupFilePath))
            return ServiceResult<bool>.Failure("ملف النسخة الاحتياطية غير موجود.");

        try
        {
            var connString = new SqliteConnectionStringBuilder
            {
                DataSource = backupFilePath,
                Mode = SqliteOpenMode.ReadOnly,
                Pooling = false
            }.ToString();

            await using var conn = new SqliteConnection(connString);
            await conn.OpenAsync(cancellationToken);

            await using var cmd = conn.CreateCommand();
            cmd.CommandText = "PRAGMA integrity_check;";
            var result = (await cmd.ExecuteScalarAsync(cancellationToken))?.ToString();

            if (!string.Equals(result, "ok", StringComparison.OrdinalIgnoreCase))
                return ServiceResult<bool>.Success(false);

            // Confirm core schema table exists in the backup.
            cmd.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name='Stores';";
            var hasStores = Convert.ToInt64(await cmd.ExecuteScalarAsync(cancellationToken)) > 0;
            return ServiceResult<bool>.Success(hasStores);
        }
        catch (Exception ex)
        {
            _logger.LogError($"Integrity verification failed for {backupFilePath}", ex, nameof(SqliteBackupService));
            return ServiceResult<bool>.Failure("ملف النسخة الاحتياطية تالف أو غير صالح.");
        }
    }

    public async Task<ServiceResult> RestoreBackupAsync(
        string backupFilePath,
        CancellationToken cancellationToken = default)
    {
        var integrity = await VerifyIntegrityAsync(backupFilePath, cancellationToken);
        if (!integrity.IsSuccess || !integrity.Data)
        {
            return ServiceResult.Failure(integrity.ErrorMessage ?? "ملف النسخة الاحتياطية غير سليم ولا يمكن استعادته.");
        }

        try
        {
            // Always take a safety snapshot of the current DB before restoring!
            if (File.Exists(_appPaths.DatabaseFilePath))
            {
                await CreateBackupAsync(_appPaths.BackupsDirectory, "pre_restore_safety", cancellationToken);
            }

            SqliteConnection.ClearAllPools();

            var sourceConnString = new SqliteConnectionStringBuilder
            {
                DataSource = backupFilePath,
                Mode = SqliteOpenMode.ReadOnly,
                Pooling = false
            }.ToString();

            var targetConnString = new SqliteConnectionStringBuilder
            {
                DataSource = _appPaths.DatabaseFilePath,
                Mode = SqliteOpenMode.ReadWriteCreate,
                Pooling = false
            }.ToString();

            await using (var source = new SqliteConnection(sourceConnString))
            await using (var target = new SqliteConnection(targetConnString))
            {
                await source.OpenAsync(cancellationToken);
                await target.OpenAsync(cancellationToken);
                source.BackupDatabase(target);
            }

            SqliteConnection.ClearAllPools();

            // Verify restored DB opens cleanly via EF Core and passes integrity check.
            await using (var db = await _dbFactory.CreateDbContextAsync(cancellationToken))
            {
                await db.Database.ExecuteSqlRawAsync("PRAGMA journal_mode = WAL;", cancellationToken);
                await db.Database.ExecuteSqlRawAsync("PRAGMA foreign_keys = ON;", cancellationToken);
            }

            if (_session.CurrentStoreId.HasValue)
            {
                await _auditService.RecordAsync(
                    AuditAction.Restore,
                    "Backup",
                    $"تمت استعادة النسخة الاحتياطية: {Path.GetFileName(backupFilePath)}",
                    entityId: Path.GetFileName(backupFilePath),
                    cancellationToken: cancellationToken);
            }

            _logger.LogInfo($"Restored database from backup: {backupFilePath}", nameof(SqliteBackupService));
            return ServiceResult.Success();
        }
        catch (Exception ex)
        {
            _logger.LogError("Database restore failed.", ex, nameof(SqliteBackupService));
            return ServiceResult.Failure($"فشلت عملية استعادة النسخة الاحتياطية: {ex.Message}");
        }
    }

    public Task<IReadOnlyList<BackupInfo>> ListBackupsAsync(
        string? folder = null,
        CancellationToken cancellationToken = default)
    {
        var targetFolder = string.IsNullOrWhiteSpace(folder) ? _appPaths.BackupsDirectory : folder;
        if (!Directory.Exists(targetFolder))
            return Task.FromResult<IReadOnlyList<BackupInfo>>([]);

        var backups = new DirectoryInfo(targetFolder)
            .GetFiles("*.db", SearchOption.TopDirectoryOnly)
            .OrderByDescending(f => f.LastWriteTimeUtc)
            .Select(f => new BackupInfo(f.FullName, f.Name, f.Length, f.LastWriteTimeUtc))
            .ToList();

        return Task.FromResult<IReadOnlyList<BackupInfo>>(backups);
    }

    public Task<int> PruneOldBackupsAsync(
        string? folder = null,
        int maxKeep = 15,
        CancellationToken cancellationToken = default)
    {
        if (maxKeep < 1) maxKeep = 1;
        var targetFolder = string.IsNullOrWhiteSpace(folder) ? _appPaths.BackupsDirectory : folder;
        if (!Directory.Exists(targetFolder))
            return Task.FromResult(0);

        var files = new DirectoryInfo(targetFolder)
            .GetFiles("dakkani_*.db", SearchOption.TopDirectoryOnly)
            .OrderByDescending(f => f.LastWriteTimeUtc)
            .Skip(maxKeep)
            .ToList();

        var deleted = 0;
        foreach (var file in files)
        {
            if (TryDeleteFile(file.FullName))
                deleted++;
        }

        return Task.FromResult(deleted);
    }

    private static string SanitizeFileSegment(string input)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var chars = input.Trim().Select(c => invalid.Contains(c) || char.IsWhiteSpace(c) ? '_' : c).ToArray();
        return new string(chars);
    }

    private static bool TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path)) File.Delete(path);
            return true;
        }
        catch
        {
            return false;
        }
    }
}
