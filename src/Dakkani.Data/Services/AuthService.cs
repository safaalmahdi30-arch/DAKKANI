using Dakkani.Application.Abstractions;
using Dakkani.Application.Common;
using Dakkani.Domain.Entities;
using Dakkani.Domain.Enums;
using Dakkani.Domain.Security;
using Microsoft.EntityFrameworkCore;

namespace Dakkani.Data.Services;

public sealed class AuthService : IAuthService
{
    private const int MaxFailedAttempts = 5;
    private static readonly TimeSpan LockoutDuration = TimeSpan.FromMinutes(5);

    private readonly IDbContextFactory<DakkaniDbContext> _dbFactory;
    private readonly IPasswordHasher _passwordHasher;
    private readonly IStoreService _storeService;
    private readonly IAuditService _auditService;
    private readonly ICurrentSession _session;
    private readonly ILocalPreferencesService _preferences;

    public AuthService(
        IDbContextFactory<DakkaniDbContext> dbFactory,
        IPasswordHasher passwordHasher,
        IStoreService storeService,
        IAuditService auditService,
        ICurrentSession session,
        ILocalPreferencesService preferences)
    {
        _dbFactory = dbFactory;
        _passwordHasher = passwordHasher;
        _storeService = storeService;
        _auditService = auditService;
        _session = session;
        _preferences = preferences;
    }

    public async Task<bool> IsFirstRunRequiredAsync(CancellationToken cancellationToken = default)
    {
        await using var db = await _dbFactory.CreateDbContextAsync(cancellationToken);
        var hasStore = await db.Stores.AnyAsync(x => !x.IsDeleted, cancellationToken);
        var hasAdmin = await db.Users.AnyAsync(x => !x.IsDeleted && x.Role == UserRole.Admin, cancellationToken);
        return !hasStore || !hasAdmin;
    }

    public async Task<ServiceResult<(Store Store, AppUser AdminUser)>> SetupFirstRunAsync(
        FirstRunSetupRequest request,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(request.StoreName))
            return ServiceResult<(Store, AppUser)>.Failure("يرجى إدخال اسم المحل.");
        if (string.IsNullOrWhiteSpace(request.AdminFullName))
            return ServiceResult<(Store, AppUser)>.Failure("يرجى إدخال الاسم الكامل للمدير.");
        if (string.IsNullOrWhiteSpace(request.AdminUsername) || request.AdminUsername.Trim().Length < 3)
            return ServiceResult<(Store, AppUser)>.Failure("اسم المستخدم يجب أن لا يقل عن 3 أحرف.");
        if (string.IsNullOrEmpty(request.AdminPassword) || request.AdminPassword.Length < 6)
            return ServiceResult<(Store, AppUser)>.Failure("كلمة المرور يجب أن لا تقل عن 6 أحرف.");
        if (!string.Equals(request.AdminPassword, request.ConfirmPassword, StringComparison.Ordinal))
            return ServiceResult<(Store, AppUser)>.Failure("كلمتا المرور غير متطابقتين.");

        if (!await IsFirstRunRequiredAsync(cancellationToken))
            return ServiceResult<(Store, AppUser)>.Failure("تم إعداد حساب المدير مسبقاً.");

        var storeResult = await _storeService.CreateStoreAsync(
            request.StoreName,
            request.StorePhone,
            request.StoreAddress,
            request.CurrencySymbol,
            cancellationToken);

        if (!storeResult.IsSuccess || storeResult.Data is null)
            return ServiceResult<(Store, AppUser)>.Failure(storeResult.ErrorMessage ?? "تعذر إنشاء ملف المحل.");

        var store = storeResult.Data;
        var (hash, salt) = _passwordHasher.HashPassword(request.AdminPassword);

        await using var db = await _dbFactory.CreateDbContextAsync(cancellationToken);
        var admin = new AppUser
        {
            StoreId = store.Id,
            Username = request.AdminUsername.Trim().ToLowerInvariant(),
            FullName = request.AdminFullName.Trim(),
            PasswordHash = hash,
            PasswordSalt = salt,
            Role = UserRole.Admin,
            IsActive = true
        };

        db.Users.Add(admin);
        foreach (var permission in PermissionKeys.All)
        {
            db.UserPermissions.Add(new UserPermission
            {
                StoreId = store.Id,
                UserId = admin.Id,
                PermissionKey = permission,
                IsGranted = true
            });
        }

        await db.SaveChangesAsync(cancellationToken);

        _session.SignIn(store, admin, PermissionKeys.All);

        await _preferences.SaveAsync(
            new LocalPreferences(store.Id, admin.Username, true, store.ThemeMode),
            cancellationToken);

        await _auditService.RecordAsync(
            AuditAction.Create,
            "AppUser",
            $"تم إنشاء أول حساب مدير ({admin.Username}) وتأسيس المحل ({store.Name}).",
            entityId: admin.Id.ToString(),
            storeIdOverride: store.Id,
            userIdOverride: admin.Id,
            usernameOverride: admin.Username,
            cancellationToken: cancellationToken);

        return ServiceResult<(Store, AppUser)>.Success((store, admin));
    }

    public async Task<ServiceResult<AppUser>> LoginAsync(
        LoginRequest request,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(request.Username) || string.IsNullOrEmpty(request.Password))
            return ServiceResult<AppUser>.Failure("يرجى إدخال اسم المستخدم وكلمة المرور.");

        var normalizedUsername = request.Username.Trim().ToLowerInvariant();
        await using var db = await _dbFactory.CreateDbContextAsync(cancellationToken);

        var store = await db.Stores
            .FirstOrDefaultAsync(x => x.Id == request.StoreId && !x.IsDeleted && x.IsActive, cancellationToken);
        if (store is null)
            return ServiceResult<AppUser>.Failure("المحل المحدد غير متاح.");

        var user = await db.Users
            .Include(x => x.Permissions)
            .FirstOrDefaultAsync(
                x => x.StoreId == request.StoreId &&
                     x.Username == normalizedUsername &&
                     !x.IsDeleted,
                cancellationToken);

        if (user is null || !user.IsActive)
        {
            await _auditService.RecordAsync(
                AuditAction.LoginFailed,
                "AppUser",
                $"محاولة دخول فاشلة للمستخدم: {normalizedUsername}",
                storeIdOverride: store.Id,
                usernameOverride: normalizedUsername,
                cancellationToken: cancellationToken);
            return ServiceResult<AppUser>.Failure("اسم المستخدم أو كلمة المرور غير صحيحة.");
        }

        if (user.LockedUntilUtc.HasValue && user.LockedUntilUtc.Value > DateTime.UtcNow)
        {
            var remaining = Math.Ceiling((user.LockedUntilUtc.Value - DateTime.UtcNow).TotalMinutes);
            return ServiceResult<AppUser>.Failure($"الحساب مقفل مؤقتاً بسبب تكرار المحاولات الخاطئة. حاول بعد {remaining:0} دقيقة.");
        }

        if (!_passwordHasher.VerifyPassword(request.Password, user.PasswordHash, user.PasswordSalt))
        {
            user.FailedLoginAttempts += 1;
            if (user.FailedLoginAttempts >= MaxFailedAttempts)
            {
                user.LockedUntilUtc = DateTime.UtcNow.Add(LockoutDuration);
            }
            await db.SaveChangesAsync(cancellationToken);

            await _auditService.RecordAsync(
                AuditAction.LoginFailed,
                "AppUser",
                $"كلمة مرور غير صحيحة للمستخدم: {user.Username} (محاولة {user.FailedLoginAttempts})",
                entityId: user.Id.ToString(),
                storeIdOverride: store.Id,
                userIdOverride: user.Id,
                usernameOverride: user.Username,
                cancellationToken: cancellationToken);

            return ServiceResult<AppUser>.Failure("اسم المستخدم أو كلمة المرور غير صحيحة.");
        }

        user.FailedLoginAttempts = 0;
        user.LockedUntilUtc = null;
        user.LastLoginAtUtc = DateTime.UtcNow;
        await db.SaveChangesAsync(cancellationToken);

        var grantedPermissions = user.Permissions
            .Where(p => p.IsGranted)
            .Select(p => p.PermissionKey)
            .ToList();

        if (user.Role == UserRole.Admin && grantedPermissions.Count == 0)
        {
            grantedPermissions.AddRange(PermissionKeys.All);
        }

        _session.SignIn(store, user, grantedPermissions);

        var prefs = await _preferences.LoadAsync(cancellationToken);
        await _preferences.SaveAsync(
            prefs with
            {
                LastStoreId = store.Id,
                RememberUsername = request.RememberUsername,
                RememberedUsername = request.RememberUsername ? user.Username : null,
                ThemeMode = store.ThemeMode
            },
            cancellationToken);

        await _auditService.RecordAsync(
            AuditAction.Login,
            "AppUser",
            $"تسجيل دخول ناجح للمستخدم: {user.FullName} ({user.Username})",
            entityId: user.Id.ToString(),
            cancellationToken: cancellationToken);

        return ServiceResult<AppUser>.Success(user);
    }

    public async Task<ServiceResult> ChangePasswordAsync(
        ChangePasswordRequest request,
        CancellationToken cancellationToken = default)
    {
        if (!_session.IsAuthenticated || !_session.CurrentUserId.HasValue)
            return ServiceResult.Failure("يجب تسجيل الدخول أولاً.");
        if (string.IsNullOrEmpty(request.NewPassword) || request.NewPassword.Length < 6)
            return ServiceResult.Failure("كلمة المرور الجديدة يجب أن لا تقل عن 6 أحرف.");
        if (!string.Equals(request.NewPassword, request.ConfirmNewPassword, StringComparison.Ordinal))
            return ServiceResult.Failure("كلمتا المرور الجديدتان غير متطابقتين.");

        await using var db = await _dbFactory.CreateDbContextAsync(cancellationToken);
        var user = await db.Users.FirstOrDefaultAsync(x => x.Id == _session.CurrentUserId.Value, cancellationToken);
        if (user is null)
            return ServiceResult.Failure("المستخدم غير موجود.");

        if (!_passwordHasher.VerifyPassword(request.CurrentPassword, user.PasswordHash, user.PasswordSalt))
            return ServiceResult.Failure("كلمة المرور الحالية غير صحيحة.");

        var (hash, salt) = _passwordHasher.HashPassword(request.NewPassword);
        user.PasswordHash = hash;
        user.PasswordSalt = salt;
        user.MustChangePassword = false;
        await db.SaveChangesAsync(cancellationToken);

        await _auditService.RecordAsync(
            AuditAction.PasswordChange,
            "AppUser",
            $"تم تغيير كلمة المرور للمستخدم: {user.Username}",
            entityId: user.Id.ToString(),
            cancellationToken: cancellationToken);

        return ServiceResult.Success();
    }

    public async Task<ServiceResult> UnlockAsync(string password, CancellationToken cancellationToken = default)
    {
        if (!_session.IsAuthenticated || !_session.CurrentUserId.HasValue)
            return ServiceResult.Failure("لا توجد جلسة نشطة.");

        await using var db = await _dbFactory.CreateDbContextAsync(cancellationToken);
        var user = await db.Users.AsNoTracking()
            .FirstOrDefaultAsync(x => x.Id == _session.CurrentUserId.Value, cancellationToken);
        if (user is null)
            return ServiceResult.Failure("المستخدم غير موجود.");

        if (!_passwordHasher.VerifyPassword(password, user.PasswordHash, user.PasswordSalt))
            return ServiceResult.Failure("كلمة المرور غير صحيحة.");

        _session.SetLocked(false);
        await _auditService.RecordAsync(
            AuditAction.Unlock,
            "AppUser",
            $"تم فك قفل النظام للمستخدم: {user.Username}",
            entityId: user.Id.ToString(),
            cancellationToken: cancellationToken);

        return ServiceResult.Success();
    }

    public async Task LockAsync(CancellationToken cancellationToken = default)
    {
        if (!_session.IsAuthenticated) return;
        _session.SetLocked(true);
        await _auditService.RecordAsync(
            AuditAction.Lock,
            "AppUser",
            $"تم قفل النظام بواسطة المستخدم: {_session.CurrentUsername}",
            entityId: _session.CurrentUserId?.ToString(),
            cancellationToken: cancellationToken);
    }

    public async Task LogoutAsync(CancellationToken cancellationToken = default)
    {
        if (_session.IsAuthenticated)
        {
            await _auditService.RecordAsync(
                AuditAction.Logout,
                "AppUser",
                $"تسجيل خروج المستخدم: {_session.CurrentUsername}",
                entityId: _session.CurrentUserId?.ToString(),
                cancellationToken: cancellationToken);
        }
        _session.SignOut();
    }
}
