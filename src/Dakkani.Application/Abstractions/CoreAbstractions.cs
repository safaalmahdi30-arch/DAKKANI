using Dakkani.Domain.Entities;
using Dakkani.Domain.Enums;

namespace Dakkani.Application.Abstractions;

/// <summary>
/// Provides persistent local data directories completely independent of the application installation directory,
/// ensuring user data survives updates and reinstalls.
/// </summary>
public interface IAppPaths
{
    string DataRoot { get; }
    string DatabaseFilePath { get; }
    string BackupsDirectory { get; }
    string LogsDirectory { get; }
    string LogosDirectory { get; }
    string ProductImagesDirectory { get; }
    string PreferencesFilePath { get; }
    void EnsureDirectoriesExist();
}

public interface IPasswordHasher
{
    (string Hash, string Salt) HashPassword(string password);
    bool VerifyPassword(string password, string storedHash, string storedSalt);
}

public interface IErrorLogger
{
    void LogInfo(string message, string? context = null);
    void LogWarning(string message, string? context = null);
    void LogError(string message, Exception? exception = null, string? context = null);
}

public interface ICurrentSession
{
    Guid? CurrentStoreId { get; }
    Store? CurrentStore { get; }
    Guid? CurrentUserId { get; }
    AppUser? CurrentUser { get; }
    string CurrentUsername { get; }
    bool IsAuthenticated { get; }
    bool IsLocked { get; }
    IReadOnlySet<string> Permissions { get; }

    void SetStore(Store store);
    void SignIn(Store store, AppUser user, IEnumerable<string> grantedPermissions);
    void SetLocked(bool locked);
    void SignOut();
    bool HasPermission(string permissionKey);
}

public interface IDatabaseInitializer
{
    Task InitializeAsync(CancellationToken cancellationToken = default);
    Task<bool> VerifyIntegrityAsync(CancellationToken cancellationToken = default);
}

public interface IAuditService
{
    Task RecordAsync(
        AuditAction action,
        string entityType,
        string description,
        string? entityId = null,
        object? oldValues = null,
        object? newValues = null,
        Guid? storeIdOverride = null,
        Guid? userIdOverride = null,
        string? usernameOverride = null,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<AuditLog>> GetRecentAsync(
        Guid storeId,
        int maxCount = 200,
        CancellationToken cancellationToken = default);
}

public interface ISequenceGenerator
{
    Task<string> NextNumberAsync(
        Guid storeId,
        DocumentType documentType,
        CancellationToken cancellationToken = default);
}
