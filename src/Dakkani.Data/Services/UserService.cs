using Dakkani.Application.Abstractions;
using Dakkani.Application.Common;
using Dakkani.Domain.Entities;
using Dakkani.Domain.Enums;
using Dakkani.Domain.Security;
using Microsoft.EntityFrameworkCore;

namespace Dakkani.Data.Services;

public sealed class UserService : IUserService
{
    private readonly IDbContextFactory<DakkaniDbContext> _dbFactory;
    private readonly IPasswordHasher _passwordHasher;
    private readonly IAuditService _auditService;

    public UserService(
        IDbContextFactory<DakkaniDbContext> dbFactory,
        IPasswordHasher passwordHasher,
        IAuditService auditService)
    {
        _dbFactory = dbFactory;
        _passwordHasher = passwordHasher;
        _auditService = auditService;
    }

    public async Task<IReadOnlyList<AppUser>> GetStoreUsersAsync(Guid storeId, CancellationToken cancellationToken = default)
    {
        await using var db = await _dbFactory.CreateDbContextAsync(cancellationToken);
        return await db.Users
            .AsNoTracking()
            .Include(u => u.Permissions)
            .Where(u => u.StoreId == storeId && !u.IsDeleted)
            .OrderBy(u => u.Role)
            .ThenBy(u => u.FullName)
            .ToListAsync(cancellationToken);
    }

    public async Task<ServiceResult<AppUser>> CreateUserAsync(
        Guid storeId,
        string fullName,
        string username,
        string password,
        UserRole role,
        string? phone = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(fullName))
            return ServiceResult<AppUser>.Failure("يرجى إدخال الاسم الكامل.");
        if (string.IsNullOrWhiteSpace(username) || username.Trim().Length < 3)
            return ServiceResult<AppUser>.Failure("اسم المستخدم يجب أن لا يقل عن 3 أحرف.");
        if (string.IsNullOrEmpty(password) || password.Length < 6)
            return ServiceResult<AppUser>.Failure("كلمة المرور يجب أن لا تقل عن 6 أحرف.");

        var normalized = username.Trim().ToLowerInvariant();
        await using var db = await _dbFactory.CreateDbContextAsync(cancellationToken);
        if (await db.Users.AnyAsync(u => u.StoreId == storeId && u.Username == normalized && !u.IsDeleted, cancellationToken))
            return ServiceResult<AppUser>.Failure("اسم المستخدم مستخدم بالفعل في هذا المحل.");

        var (hash, salt) = _passwordHasher.HashPassword(password);
        var user = new AppUser
        {
            StoreId = storeId,
            FullName = fullName.Trim(),
            Username = normalized,
            PasswordHash = hash,
            PasswordSalt = salt,
            Role = role,
            Phone = phone?.Trim(),
            IsActive = true
        };

        db.Users.Add(user);
        foreach (var key in PermissionKeys.GetDefaultPermissionsForRole(role))
        {
            db.UserPermissions.Add(new UserPermission
            {
                StoreId = storeId,
                UserId = user.Id,
                PermissionKey = key,
                IsGranted = true
            });
        }

        await db.SaveChangesAsync(cancellationToken);

        await _auditService.RecordAsync(
            AuditAction.Create,
            "AppUser",
            $"تم إنشاء مستخدم جديد: {user.FullName} ({user.Username}) بدور {role}",
            entityId: user.Id.ToString(),
            storeIdOverride: storeId,
            cancellationToken: cancellationToken);

        return ServiceResult<AppUser>.Success(user);
    }

    public async Task<ServiceResult> SetUserActiveStateAsync(Guid userId, bool isActive, CancellationToken cancellationToken = default)
    {
        await using var db = await _dbFactory.CreateDbContextAsync(cancellationToken);
        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == userId && !u.IsDeleted, cancellationToken);
        if (user is null)
            return ServiceResult.Failure("المستخدم غير موجود.");

        if (!isActive && user.Role == UserRole.Admin)
        {
            var otherActiveAdmins = await db.Users.CountAsync(
                u => u.StoreId == user.StoreId && u.Id != user.Id && u.Role == UserRole.Admin && u.IsActive && !u.IsDeleted,
                cancellationToken);
            if (otherActiveAdmins == 0)
                return ServiceResult.Failure("لا يمكن تعطيل حساب المدير الوحيد النشط في المحل.");
        }

        user.IsActive = isActive;
        await db.SaveChangesAsync(cancellationToken);

        await _auditService.RecordAsync(
            AuditAction.Update,
            "AppUser",
            isActive ? $"تم تفعيل حساب المستخدم: {user.Username}" : $"تم تعطيل حساب المستخدم: {user.Username}",
            entityId: user.Id.ToString(),
            storeIdOverride: user.StoreId,
            cancellationToken: cancellationToken);

        return ServiceResult.Success();
    }

    public async Task<ServiceResult> UpdateUserPermissionsAsync(
        Guid userId,
        IEnumerable<string> grantedPermissionKeys,
        CancellationToken cancellationToken = default)
    {
        await using var db = await _dbFactory.CreateDbContextAsync(cancellationToken);
        var user = await db.Users
            .Include(u => u.Permissions)
            .FirstOrDefaultAsync(u => u.Id == userId && !u.IsDeleted, cancellationToken);

        if (user is null)
            return ServiceResult.Failure("المستخدم غير موجود.");

        var desired = new HashSet<string>(grantedPermissionKeys, StringComparer.OrdinalIgnoreCase);
        db.UserPermissions.RemoveRange(user.Permissions);

        foreach (var key in desired)
        {
            db.UserPermissions.Add(new UserPermission
            {
                StoreId = user.StoreId,
                UserId = user.Id,
                PermissionKey = key,
                IsGranted = true
            });
        }

        await db.SaveChangesAsync(cancellationToken);

        await _auditService.RecordAsync(
            AuditAction.PermissionChange,
            "AppUser",
            $"تم تحديث صلاحيات المستخدم: {user.Username} ({desired.Count} صلاحية)",
            entityId: user.Id.ToString(),
            storeIdOverride: user.StoreId,
            cancellationToken: cancellationToken);

        return ServiceResult.Success();
    }
}
