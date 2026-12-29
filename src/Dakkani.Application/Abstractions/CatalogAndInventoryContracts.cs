using Dakkani.Application.Common;
using Dakkani.Domain.Entities;
using Dakkani.Domain.Enums;

namespace Dakkani.Application.Abstractions;

// ===== Category & Unit DTOs =====

public sealed record CategoryRequest(
    Guid StoreId,
    string Name,
    string? Code = null,
    string? Description = null,
    Guid? ParentCategoryId = null);

public sealed record UnitRequest(
    Guid StoreId,
    string Name,
    string? Symbol = null);

// ===== Product DTOs =====

public sealed record ProductUnitInput(
    Guid UnitId,
    decimal ConversionFactorToBase,
    string? Barcode = null,
    decimal? PurchasePrice = null,
    decimal? SalePrice = null,
    bool IsDefaultPurchaseUnit = false,
    bool IsDefaultSaleUnit = false);

public sealed record ProductVariantInput(
    string VariantName,
    string? Color = null,
    string? Size = null,
    string? Sku = null,
    string? Barcode = null,
    decimal? SalePriceOverride = null,
    decimal? PurchasePriceOverride = null);

public sealed record ProductCreateRequest(
    Guid StoreId,
    string Name,
    string? Code,
    string? Barcode,
    Guid? CategoryId,
    Guid BaseUnitId,
    decimal PurchasePrice,
    decimal SalePrice,
    decimal MinimumStock,
    decimal OpeningQuantity = 0m,
    string? Notes = null,
    string? ImagePath = null,
    bool HasVariants = false,
    IReadOnlyList<ProductUnitInput>? AdditionalUnits = null,
    IReadOnlyList<ProductVariantInput>? Variants = null);

public sealed record ProductUpdateRequest(
    Guid ProductId,
    Guid StoreId,
    string Name,
    string Code,
    string? Barcode,
    Guid? CategoryId,
    Guid BaseUnitId,
    decimal PurchasePrice,
    decimal SalePrice,
    decimal MinimumStock,
    string? Notes = null,
    string? ImagePath = null,
    bool HasVariants = false,
    bool IsActive = true,
    string? PriceChangeReason = null,
    IReadOnlyList<ProductUnitInput>? AdditionalUnits = null,
    IReadOnlyList<ProductVariantInput>? Variants = null);

public sealed record ProductFilter(
    Guid StoreId,
    string? SearchText = null,
    Guid? CategoryId = null,
    bool LowStockOnly = false,
    bool OutOfStockOnly = false,
    bool IncludeInactive = false);

public sealed record ProductListItem(
    Guid Id,
    int ProductNumber,
    string Name,
    string Code,
    string? Barcode,
    Guid? CategoryId,
    string CategoryName,
    Guid BaseUnitId,
    string BaseUnitName,
    decimal PurchasePrice,
    decimal AverageCost,
    decimal SalePrice,
    decimal CurrentQuantity,
    decimal MinimumStock,
    bool HasVariants,
    bool IsActive,
    string StockStatus);

public sealed record CsvImportResult(
    int ImportedCount,
    int SkippedCount,
    IReadOnlyList<string> Errors);

// ===== Inventory DTOs =====

public sealed record StockInRequest(
    Guid StoreId,
    Guid ProductId,
    Guid? UnitId,
    decimal Quantity,
    decimal UnitCostInSelectedUnit,
    StockMovementType MovementType,
    string Reason,
    string? ReferenceNumber = null,
    Guid? VariantId = null);

public sealed record StockOutRequest(
    Guid StoreId,
    Guid ProductId,
    Guid? UnitId,
    decimal Quantity,
    StockMovementType MovementType,
    string Reason,
    string? ReferenceNumber = null,
    Guid? VariantId = null);

public sealed record StockMovementFilter(
    Guid StoreId,
    Guid? ProductId = null,
    StockMovementType? MovementType = null,
    DateTime? FromUtc = null,
    DateTime? ToUtc = null,
    int MaxCount = 300);

public sealed record StockMovementListItem(
    Guid Id,
    DateTime MovementDateUtc,
    Guid ProductId,
    string ProductName,
    string ProductCode,
    StockMovementType MovementType,
    string MovementTypeArabic,
    decimal QuantityChangeBase,
    decimal BalanceAfterBase,
    decimal UnitCost,
    decimal TotalCost,
    string Reason,
    string? ReferenceNumber,
    string Username);

public sealed record StockCountLineInput(
    Guid ProductId,
    decimal ActualQuantity,
    string? Notes = null,
    Guid? VariantId = null);

// ===== Service Contracts =====

public interface ICategoryService
{
    Task<IReadOnlyList<Category>> GetAllAsync(Guid storeId, CancellationToken cancellationToken = default);
    Task<ServiceResult<Category>> CreateAsync(CategoryRequest request, CancellationToken cancellationToken = default);
    Task<ServiceResult<Category>> UpdateAsync(Guid categoryId, CategoryRequest request, CancellationToken cancellationToken = default);
    Task<ServiceResult> DeleteAsync(Guid storeId, Guid categoryId, CancellationToken cancellationToken = default);
}

public interface IUnitService
{
    Task<IReadOnlyList<UnitOfMeasure>> GetAllAsync(Guid storeId, CancellationToken cancellationToken = default);
    Task<ServiceResult<UnitOfMeasure>> CreateAsync(UnitRequest request, CancellationToken cancellationToken = default);
    Task<ServiceResult<UnitOfMeasure>> UpdateAsync(Guid unitId, UnitRequest request, CancellationToken cancellationToken = default);
    Task<ServiceResult> DeleteAsync(Guid storeId, Guid unitId, CancellationToken cancellationToken = default);
}

public interface IProductService
{
    Task<IReadOnlyList<ProductListItem>> GetProductsAsync(ProductFilter filter, CancellationToken cancellationToken = default);
    Task<Product?> GetByIdAsync(Guid storeId, Guid productId, CancellationToken cancellationToken = default);
    Task<Product?> FindByBarcodeOrCodeAsync(Guid storeId, string query, CancellationToken cancellationToken = default);
    Task<ServiceResult<Product>> CreateAsync(ProductCreateRequest request, CancellationToken cancellationToken = default);
    Task<ServiceResult<Product>> UpdateAsync(ProductUpdateRequest request, CancellationToken cancellationToken = default);
    Task<ServiceResult> DeleteOrDeactivateAsync(Guid storeId, Guid productId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<ProductPriceHistory>> GetPriceHistoryAsync(Guid storeId, Guid productId, CancellationToken cancellationToken = default);
    Task<ServiceResult<string>> ExportToCsvAsync(Guid storeId, string filePath, CancellationToken cancellationToken = default);
    Task<ServiceResult<CsvImportResult>> ImportFromCsvAsync(Guid storeId, string filePath, CancellationToken cancellationToken = default);
}

public interface IInventoryService
{
    Task<ServiceResult<StockMovement>> RecordStockInAsync(StockInRequest request, CancellationToken cancellationToken = default);
    Task<ServiceResult<StockMovement>> RecordStockOutAsync(StockOutRequest request, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<StockMovementListItem>> GetMovementsAsync(StockMovementFilter filter, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<ProductListItem>> GetLowStockAlertsAsync(Guid storeId, CancellationToken cancellationToken = default);
    Task<ServiceResult<StockCountSession>> StartStockCountAsync(Guid storeId, string? notes = null, CancellationToken cancellationToken = default);
    Task<StockCountSession?> GetStockCountSessionAsync(Guid storeId, Guid sessionId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<StockCountSession>> GetStockCountSessionsAsync(Guid storeId, CancellationToken cancellationToken = default);
    Task<ServiceResult> SaveStockCountLinesAsync(Guid storeId, Guid sessionId, IReadOnlyList<StockCountLineInput> lines, CancellationToken cancellationToken = default);
    Task<ServiceResult<StockCountSession>> CompleteStockCountAsync(Guid storeId, Guid sessionId, CancellationToken cancellationToken = default);
}
