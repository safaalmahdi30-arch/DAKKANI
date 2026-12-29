namespace Dakkani.Domain.Common;

/// <summary>
/// Base entity with a stable globally-unique identifier (future Android sync ready)
/// and soft-delete metadata so financial history is never silently destroyed.
/// </summary>
public abstract class BaseEntity
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime? UpdatedAtUtc { get; set; }
    public bool IsDeleted { get; set; }
}

/// <summary>
/// Base entity strictly scoped to a single store/shop for complete data isolation.
/// </summary>
public abstract class StoreScopedEntity : BaseEntity
{
    public Guid StoreId { get; set; }
}
