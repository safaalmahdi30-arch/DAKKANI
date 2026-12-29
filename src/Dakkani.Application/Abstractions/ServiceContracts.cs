using Dakkani.Application.Common;
using Dakkani.Domain.Entities;
using Dakkani.Domain.Enums;

namespace Dakkani.Application.Abstractions;

public sealed record FirstRunSetupRequest(
    string StoreName,
    string? StorePhone,
    string? StoreAddress,
    string AdminFullName,
    string AdminUsername,
    string AdminPassword,
    string ConfirmPassword,
    string CurrencySymbol = "ر.ي");

public sealed record LoginRequest(
    Guid StoreId,
    string Username,
    string Password,
    bool RememberUsername);

public sealed record ChangePasswordRequest(
    string CurrentPassword,
    string NewPassword,
    string ConfirmNewPassword);

public sealed record StoreUpdateRequest(
    Guid StoreId,
    string Name,
    string Slogan,
    string? Phone,
    string? Address,
    string? InvoiceHeaderText,
    string? InvoiceFooterText,
    int ThermalPaperWidthMm,
    ThemeMode ThemeMode,
    bool AutoBackupEnabled,
    string? BackupFolderPath,
    int MaxBackupCount);

public sealed record BackupInfo(
    string FilePath,
    string FileName,
    long SizeBytes,
    DateTime CreatedAtUtc);

public sealed record DashboardUserItem(
    Guid Id,
    string FullName,
    string Username,
    string RoleArabic,
    bool IsActive,
    string StatusArabic);

public sealed record DashboardAccountItem(
    string Code,
    string Name,
    string AccountTypeArabic);

public sealed record DashboardActivityItem(
    DateTime TimestampUtc,
    string Username,
    string ActionArabic,
    string Description);

public sealed record DashboardSnapshot(
    decimal TodaySales,
    decimal TodayNetProfit,
    decimal TodayCashSales,
    decimal TodayCreditSales,
    decimal TodayReceipts,
    decimal TodayPayments,
    decimal CashboxBalance,
    decimal CustomerDebts,
    decimal SupplierPayables,
    decimal InventoryValue,
    int ProductCount,
    int LowStockCount,
    int UsersCount,
    int AuditLogsCount,
    IReadOnlyList<AuditLog> RecentActivities,
    int AccountsCount,
    IReadOnlyList<DashboardUserItem> Users,
    IReadOnlyList<DashboardAccountItem> Accounts,
    IReadOnlyList<DashboardActivityItem> RecentActivityItems);

public sealed record LocalPreferences(
    Guid? LastStoreId,
    string? RememberedUsername,
    bool RememberUsername,
    ThemeMode ThemeMode);

public interface ILocalPreferencesService
{
    Task<LocalPreferences> LoadAsync(CancellationToken cancellationToken = default);
    Task SaveAsync(LocalPreferences preferences, CancellationToken cancellationToken = default);
}

public interface IAuthService
{
    Task<bool> IsFirstRunRequiredAsync(CancellationToken cancellationToken = default);
    Task<ServiceResult<(Store Store, AppUser AdminUser)>> SetupFirstRunAsync(
        FirstRunSetupRequest request,
        CancellationToken cancellationToken = default);
    Task<ServiceResult<AppUser>> LoginAsync(
        LoginRequest request,
        CancellationToken cancellationToken = default);
    Task<ServiceResult> ChangePasswordAsync(
        ChangePasswordRequest request,
        CancellationToken cancellationToken = default);
    Task<ServiceResult> UnlockAsync(
        string password,
        CancellationToken cancellationToken = default);
    Task LockAsync(CancellationToken cancellationToken = default);
    Task LogoutAsync(CancellationToken cancellationToken = default);
}

public interface IStoreService
{
    Task<IReadOnlyList<Store>> GetActiveStoresAsync(CancellationToken cancellationToken = default);
    Task<Store?> GetByIdAsync(Guid storeId, CancellationToken cancellationToken = default);
    Task<ServiceResult<Store>> CreateStoreAsync(
        string name,
        string? phone,
        string? address,
        string currencySymbol = "ر.ي",
        CancellationToken cancellationToken = default);
    Task<ServiceResult<Store>> UpdateStoreAsync(
        StoreUpdateRequest request,
        CancellationToken cancellationToken = default);
    Task SeedStoreDefaultsAsync(Guid storeId, CancellationToken cancellationToken = default);
}

public interface IBackupService
{
    Task<ServiceResult<BackupInfo>> CreateBackupAsync(
        string? destinationFolder = null,
        string? label = null,
        CancellationToken cancellationToken = default);
    Task<ServiceResult<bool>> VerifyIntegrityAsync(
        string backupFilePath,
        CancellationToken cancellationToken = default);
    Task<ServiceResult> RestoreBackupAsync(
        string backupFilePath,
        CancellationToken cancellationToken = default);
    Task<IReadOnlyList<BackupInfo>> ListBackupsAsync(
        string? folder = null,
        CancellationToken cancellationToken = default);
    Task<int> PruneOldBackupsAsync(
        string? folder = null,
        int maxKeep = 15,
        CancellationToken cancellationToken = default);
}

public interface IDashboardSummaryService
{
    Task<DashboardSnapshot> GetSnapshotAsync(
        Guid storeId,
        DateTime? localDate = null,
        CancellationToken cancellationToken = default);
}

public interface IUserService
{
    Task<IReadOnlyList<AppUser>> GetStoreUsersAsync(Guid storeId, CancellationToken cancellationToken = default);
    Task<ServiceResult<AppUser>> CreateUserAsync(
        Guid storeId,
        string fullName,
        string username,
        string password,
        UserRole role,
        string? phone = null,
        CancellationToken cancellationToken = default);
    Task<ServiceResult> SetUserActiveStateAsync(Guid userId, bool isActive, CancellationToken cancellationToken = default);
    Task<ServiceResult> UpdateUserPermissionsAsync(
        Guid userId,
        IEnumerable<string> grantedPermissionKeys,
        CancellationToken cancellationToken = default);
}
