using Dakkani.Domain.Common;
using Dakkani.Domain.Enums;

namespace Dakkani.Domain.Entities;

public class AppUser : StoreScopedEntity
{
    public string Username { get; set; } = string.Empty;
    public string FullName { get; set; } = string.Empty;
    public string PasswordHash { get; set; } = string.Empty;
    public string PasswordSalt { get; set; } = string.Empty;
    public UserRole Role { get; set; } = UserRole.Cashier;
    public bool IsActive { get; set; } = true;
    public bool MustChangePassword { get; set; }
    public DateTime? LastLoginAtUtc { get; set; }
    public int FailedLoginAttempts { get; set; }
    public DateTime? LockedUntilUtc { get; set; }
    public string? Phone { get; set; }
    public string? Notes { get; set; }

    public ICollection<UserPermission> Permissions { get; set; } = new List<UserPermission>();
}

public class UserPermission : StoreScopedEntity
{
    public Guid UserId { get; set; }
    public AppUser? User { get; set; }
    public string PermissionKey { get; set; } = string.Empty;
    public bool IsGranted { get; set; } = true;
}

public class AuditLog : StoreScopedEntity
{
    public Guid? UserId { get; set; }
    public string Username { get; set; } = string.Empty;
    public AuditAction Action { get; set; }
    public string EntityType { get; set; } = string.Empty;
    public string? EntityId { get; set; }
    public string Description { get; set; } = string.Empty;
    public string? OldValuesJson { get; set; }
    public string? NewValuesJson { get; set; }
    public string MachineName { get; set; } = string.Empty;
    public DateTime TimestampUtc { get; set; } = DateTime.UtcNow;
}
