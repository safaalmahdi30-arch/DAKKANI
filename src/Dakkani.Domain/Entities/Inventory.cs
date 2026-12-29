using Dakkani.Domain.Common;
using Dakkani.Domain.Enums;

namespace Dakkani.Domain.Entities;

/// <summary>
/// Immutable stock ledger entry. Product quantity must NEVER be changed without a recorded movement.
/// </summary>
public class StockMovement : StoreScopedEntity
{
    public Guid ProductId { get; set; }
    public Product? Product { get; set; }
    public Guid? VariantId { get; set; }
    public StockMovementType MovementType { get; set; }
    /// <summary>
    /// Signed quantity change in base units (+ for inbound, - for outbound).
    /// </summary>
    public decimal QuantityChangeBase { get; set; }
    public decimal BalanceAfterBase { get; set; }
    public decimal UnitCost { get; set; }
    public decimal TotalCost { get; set; }
    public string? ReferenceType { get; set; }
    public Guid? ReferenceId { get; set; }
    public string? ReferenceNumber { get; set; }
    public string Reason { get; set; } = string.Empty;
    public Guid? UserId { get; set; }
    public string Username { get; set; } = string.Empty;
    public DateTime MovementDateUtc { get; set; } = DateTime.UtcNow;
}

public class StockCountSession : StoreScopedEntity
{
    public string SessionNumber { get; set; } = string.Empty;
    public DateTime CountDateUtc { get; set; } = DateTime.UtcNow;
    public StockCountStatus Status { get; set; } = StockCountStatus.Open;
    public string? Notes { get; set; }
    public Guid? UserId { get; set; }
    public string Username { get; set; } = string.Empty;
    public DateTime? CompletedAtUtc { get; set; }

    public ICollection<StockCountLine> Lines { get; set; } = new List<StockCountLine>();
}

public class StockCountLine : StoreScopedEntity
{
    public Guid SessionId { get; set; }
    public StockCountSession? Session { get; set; }
    public Guid ProductId { get; set; }
    public Product? Product { get; set; }
    public Guid? VariantId { get; set; }
    public decimal SystemQuantity { get; set; }
    public decimal ActualQuantity { get; set; }
    public decimal DifferenceQuantity => ActualQuantity - SystemQuantity;
    public decimal UnitCostAtCount { get; set; }
    public decimal DifferenceValue => MoneyRules.RoundAmount(DifferenceQuantity * UnitCostAtCount);
    public string? Notes { get; set; }
}
