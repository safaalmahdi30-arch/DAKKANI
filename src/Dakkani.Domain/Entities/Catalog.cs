using Dakkani.Domain.Common;

namespace Dakkani.Domain.Entities;

public class Category : StoreScopedEntity
{
    public string Name { get; set; } = string.Empty;
    public string? Code { get; set; }
    public string? Description { get; set; }
    public Guid? ParentCategoryId { get; set; }
    public bool IsActive { get; set; } = true;
}

public class UnitOfMeasure : StoreScopedEntity
{
    public string Name { get; set; } = string.Empty;
    public string? Symbol { get; set; }
    public bool IsSystemDefault { get; set; }
    public bool IsActive { get; set; } = true;
}

public class Product : StoreScopedEntity
{
    public int ProductNumber { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Code { get; set; } = string.Empty;
    public string? Barcode { get; set; }
    public Guid? CategoryId { get; set; }
    public Category? Category { get; set; }

    public Guid BaseUnitId { get; set; }
    public UnitOfMeasure? BaseUnit { get; set; }

    public decimal PurchasePrice { get; set; }
    /// <summary>
    /// Moving weighted average cost in base unit, stored at 4 decimal precision.
    /// </summary>
    public decimal AverageCost { get; set; }
    public decimal SalePrice { get; set; }
    public decimal CurrentQuantity { get; set; }
    public decimal MinimumStock { get; set; }

    public string? ImagePath { get; set; }
    public string? Notes { get; set; }
    public bool HasVariants { get; set; }
    public bool IsActive { get; set; } = true;

    public ICollection<ProductUnit> AdditionalUnits { get; set; } = new List<ProductUnit>();
    public ICollection<ProductVariant> Variants { get; set; } = new List<ProductVariant>();
    public ICollection<ProductPriceHistory> PriceHistory { get; set; } = new List<ProductPriceHistory>();
}

/// <summary>
/// Additional selling/purchasing unit with conversion factor to base unit.
/// Example: 1 Carton = 12 Pieces => ConversionFactorToBase = 12.
/// </summary>
public class ProductUnit : StoreScopedEntity
{
    public Guid ProductId { get; set; }
    public Product? Product { get; set; }
    public Guid UnitId { get; set; }
    public UnitOfMeasure? Unit { get; set; }
    public decimal ConversionFactorToBase { get; set; } = 1m;
    public string? Barcode { get; set; }
    public decimal? PurchasePrice { get; set; }
    public decimal? SalePrice { get; set; }
    public bool IsDefaultPurchaseUnit { get; set; }
    public bool IsDefaultSaleUnit { get; set; }
}

/// <summary>
/// Optional variant attributes such as color, size, or model.
/// </summary>
public class ProductVariant : StoreScopedEntity
{
    public Guid ProductId { get; set; }
    public Product? Product { get; set; }
    public string VariantName { get; set; } = string.Empty;
    public string? Color { get; set; }
    public string? Size { get; set; }
    public string? Sku { get; set; }
    public string? Barcode { get; set; }
    public decimal? SalePriceOverride { get; set; }
    public decimal? PurchasePriceOverride { get; set; }
    public decimal CurrentQuantity { get; set; }
    public bool IsActive { get; set; } = true;
}

public class ProductPriceHistory : StoreScopedEntity
{
    public Guid ProductId { get; set; }
    public Product? Product { get; set; }
    public string ChangeType { get; set; } = string.Empty; // PurchasePrice, SalePrice, AverageCost
    public decimal OldPrice { get; set; }
    public decimal NewPrice { get; set; }
    public Guid? ChangedByUserId { get; set; }
    public string? Reason { get; set; }
    public DateTime ChangedAtUtc { get; set; } = DateTime.UtcNow;
}
