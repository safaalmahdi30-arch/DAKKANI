using System.Globalization;
using System.Text;
using Dakkani.Application.Abstractions;
using Dakkani.Application.Common;
using Dakkani.Domain.Common;
using Dakkani.Domain.Entities;
using Dakkani.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace Dakkani.Data.Services;

public sealed class ProductService : IProductService
{
    private readonly IDbContextFactory<DakkaniDbContext> _dbFactory;
    private readonly IAuditService _auditService;
    private readonly ICurrentSession _session;

    public ProductService(
        IDbContextFactory<DakkaniDbContext> dbFactory,
        IAuditService auditService,
        ICurrentSession session)
    {
        _dbFactory = dbFactory;
        _auditService = auditService;
        _session = session;
    }

    public async Task<IReadOnlyList<ProductListItem>> GetProductsAsync(ProductFilter filter, CancellationToken cancellationToken = default)
    {
        await using var db = await _dbFactory.CreateDbContextAsync(cancellationToken);

        var query = db.Products
            .AsNoTracking()
            .Include(x => x.Category)
            .Include(x => x.BaseUnit)
            .Where(x => x.StoreId == filter.StoreId && !x.IsDeleted);

        if (!filter.IncludeInactive)
            query = query.Where(x => x.IsActive);

        if (filter.CategoryId.HasValue)
            query = query.Where(x => x.CategoryId == filter.CategoryId.Value);

        if (!string.IsNullOrWhiteSpace(filter.SearchText))
        {
            var term = filter.SearchText.Trim().ToLowerInvariant();
            query = query.Where(x =>
                x.Name.ToLower().Contains(term) ||
                x.Code.ToLower().Contains(term) ||
                (x.Barcode != null && x.Barcode.ToLower().Contains(term)));
        }

        var products = await query
            .OrderBy(x => x.ProductNumber)
            .ThenBy(x => x.Name)
            .ToListAsync(cancellationToken);

        var result = products.Select(MapToListItem);

        if (filter.OutOfStockOnly)
            result = result.Where(x => x.CurrentQuantity <= 0m);
        else if (filter.LowStockOnly)
            result = result.Where(x => x.CurrentQuantity <= x.MinimumStock);

        return result.ToList();
    }

    public async Task<Product?> GetByIdAsync(Guid storeId, Guid productId, CancellationToken cancellationToken = default)
    {
        await using var db = await _dbFactory.CreateDbContextAsync(cancellationToken);
        return await db.Products
            .AsNoTracking()
            .Include(x => x.Category)
            .Include(x => x.BaseUnit)
            .Include(x => x.AdditionalUnits.Where(u => !u.IsDeleted))
                .ThenInclude(u => u.Unit)
            .Include(x => x.Variants.Where(v => !v.IsDeleted))
            .FirstOrDefaultAsync(x => x.Id == productId && x.StoreId == storeId && !x.IsDeleted, cancellationToken);
    }

    public async Task<Product?> FindByBarcodeOrCodeAsync(Guid storeId, string query, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(query)) return null;
        var term = query.Trim();

        await using var db = await _dbFactory.CreateDbContextAsync(cancellationToken);
        var direct = await db.Products
            .AsNoTracking()
            .Include(x => x.BaseUnit)
            .Include(x => x.AdditionalUnits.Where(u => !u.IsDeleted)).ThenInclude(u => u.Unit)
            .Include(x => x.Variants.Where(v => !v.IsDeleted))
            .FirstOrDefaultAsync(
                x => x.StoreId == storeId && !x.IsDeleted && x.IsActive &&
                     (x.Barcode == term || x.Code == term),
                cancellationToken);
        if (direct is not null) return direct;

        var byUnit = await db.ProductUnits
            .AsNoTracking()
            .Where(u => u.StoreId == storeId && !u.IsDeleted && u.Barcode == term)
            .Select(u => u.ProductId)
            .FirstOrDefaultAsync(cancellationToken);
        if (byUnit != Guid.Empty)
            return await GetByIdAsync(storeId, byUnit, cancellationToken);

        var byVariant = await db.ProductVariants
            .AsNoTracking()
            .Where(v => v.StoreId == storeId && !v.IsDeleted && v.Barcode == term)
            .Select(v => v.ProductId)
            .FirstOrDefaultAsync(cancellationToken);
        if (byVariant != Guid.Empty)
            return await GetByIdAsync(storeId, byVariant, cancellationToken);

        return null;
    }

    public async Task<ServiceResult<Product>> CreateAsync(ProductCreateRequest request, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(request.Name))
            return ServiceResult<Product>.Failure("يرجى إدخال اسم الصنف.");
        if (request.BaseUnitId == Guid.Empty)
            return ServiceResult<Product>.Failure("يرجى اختيار الوحدة الأساسية للصنف.");
        if (request.PurchasePrice < 0m)
            return ServiceResult<Product>.Failure("سعر الشراء لا يمكن أن يكون سالباً.");
        if (request.SalePrice < 0m)
            return ServiceResult<Product>.Failure("سعر البيع لا يمكن أن يكون سالباً.");
        if (request.MinimumStock < 0m)
            return ServiceResult<Product>.Failure("الحد الأدنى للمخزون لا يمكن أن يكون سالباً.");
        if (request.OpeningQuantity < 0m)
            return ServiceResult<Product>.Failure("الرصيد الافتتاحي لا يمكن أن يكون سالباً.");

        await using var db = await _dbFactory.CreateDbContextAsync(cancellationToken);

        var baseUnitExists = await db.Units.AnyAsync(
            x => x.Id == request.BaseUnitId && x.StoreId == request.StoreId && !x.IsDeleted,
            cancellationToken);
        if (!baseUnitExists)
            return ServiceResult<Product>.Failure("الوحدة الأساسية غير صالحة لهذا المحل.");

        var nextNumber = (await db.Products
            .Where(x => x.StoreId == request.StoreId)
            .Select(x => (int?)x.ProductNumber)
            .MaxAsync(cancellationToken) ?? 0) + 1;

        var code = string.IsNullOrWhiteSpace(request.Code) ? $"P-{nextNumber:D4}" : request.Code.Trim();
        var barcode = string.IsNullOrWhiteSpace(request.Barcode) ? null : request.Barcode.Trim();

        if (await db.Products.AnyAsync(x => x.StoreId == request.StoreId && !x.IsDeleted && x.Code == code, cancellationToken))
            return ServiceResult<Product>.Failure($"كود الصنف ({code}) مستخدم بالفعل.");

        var barcodeCheck = await EnsureBarcodesUniqueAsync(
            db,
            request.StoreId,
            null,
            CollectAllBarcodes(barcode, request.AdditionalUnits, request.Variants),
            cancellationToken);
        if (!barcodeCheck.IsSuccess)
            return ServiceResult<Product>.Failure(barcodeCheck.ErrorMessage!);

        await using var tx = await db.Database.BeginTransactionAsync(cancellationToken);

        var purchasePrice = MoneyRules.RoundCost(request.PurchasePrice);
        var salePrice = MoneyRules.RoundAmount(request.SalePrice);
        var openingQty = MoneyRules.RoundQuantity(request.OpeningQuantity);

        var product = new Product
        {
            StoreId = request.StoreId,
            ProductNumber = nextNumber,
            Name = request.Name.Trim(),
            Code = code,
            Barcode = barcode,
            CategoryId = request.CategoryId,
            BaseUnitId = request.BaseUnitId,
            PurchasePrice = purchasePrice,
            AverageCost = purchasePrice,
            SalePrice = salePrice,
            CurrentQuantity = openingQty,
            MinimumStock = MoneyRules.RoundQuantity(request.MinimumStock),
            ImagePath = request.ImagePath,
            Notes = string.IsNullOrWhiteSpace(request.Notes) ? null : request.Notes.Trim(),
            HasVariants = request.HasVariants || (request.Variants?.Count > 0),
            IsActive = true
        };

        if (request.AdditionalUnits is not null)
        {
            foreach (var u in request.AdditionalUnits)
            {
                if (u.UnitId == request.BaseUnitId)
                    return ServiceResult<Product>.Failure("لا يمكن تكرار الوحدة الأساسية ضمن الوحدات الإضافية.");
                if (u.ConversionFactorToBase <= 0m)
                    return ServiceResult<Product>.Failure("معامل التحويل للوحدة الإضافية يجب أن يكون أكبر من صفر.");

                product.AdditionalUnits.Add(new ProductUnit
                {
                    StoreId = request.StoreId,
                    UnitId = u.UnitId,
                    ConversionFactorToBase = MoneyRules.RoundQuantity(u.ConversionFactorToBase),
                    Barcode = string.IsNullOrWhiteSpace(u.Barcode) ? null : u.Barcode.Trim(),
                    PurchasePrice = u.PurchasePrice.HasValue ? MoneyRules.RoundCost(u.PurchasePrice.Value) : null,
                    SalePrice = u.SalePrice.HasValue ? MoneyRules.RoundAmount(u.SalePrice.Value) : null,
                    IsDefaultPurchaseUnit = u.IsDefaultPurchaseUnit,
                    IsDefaultSaleUnit = u.IsDefaultSaleUnit
                });
            }
        }

        if (request.Variants is not null)
        {
            foreach (var v in request.Variants)
            {
                if (string.IsNullOrWhiteSpace(v.VariantName)) continue;
                product.Variants.Add(new ProductVariant
                {
                    StoreId = request.StoreId,
                    VariantName = v.VariantName.Trim(),
                    Color = string.IsNullOrWhiteSpace(v.Color) ? null : v.Color.Trim(),
                    Size = string.IsNullOrWhiteSpace(v.Size) ? null : v.Size.Trim(),
                    Sku = string.IsNullOrWhiteSpace(v.Sku) ? null : v.Sku.Trim(),
                    Barcode = string.IsNullOrWhiteSpace(v.Barcode) ? null : v.Barcode.Trim(),
                    SalePriceOverride = v.SalePriceOverride.HasValue ? MoneyRules.RoundAmount(v.SalePriceOverride.Value) : null,
                    PurchasePriceOverride = v.PurchasePriceOverride.HasValue ? MoneyRules.RoundCost(v.PurchasePriceOverride.Value) : null,
                    CurrentQuantity = 0m,
                    IsActive = true
                });
            }
        }

        db.Products.Add(product);

        // If an opening quantity was supplied during product creation, ALWAYS record a documented movement.
        if (openingQty > 0m)
        {
            db.StockMovements.Add(new StockMovement
            {
                StoreId = request.StoreId,
                ProductId = product.Id,
                MovementType = StockMovementType.OpeningBalance,
                QuantityChangeBase = openingQty,
                BalanceAfterBase = openingQty,
                UnitCost = purchasePrice,
                TotalCost = MoneyRules.RoundAmount(openingQty * purchasePrice),
                ReferenceType = "ProductOpening",
                ReferenceId = product.Id,
                ReferenceNumber = product.Code,
                Reason = "رصيد افتتاحي عند إنشاء الصنف",
                UserId = _session.CurrentUserId,
                Username = _session.CurrentUsername,
                MovementDateUtc = DateTime.UtcNow
            });
        }

        await db.SaveChangesAsync(cancellationToken);
        await tx.CommitAsync(cancellationToken);

        await _auditService.RecordAsync(
            AuditAction.Create,
            "Product",
            $"تم إضافة صنف: {product.Name} ({product.Code}) — سعر البيع: {MoneyRules.Format(product.SalePrice)}",
            entityId: product.Id.ToString(),
            storeIdOverride: request.StoreId,
            cancellationToken: cancellationToken);

        return ServiceResult<Product>.Success(product);
    }

    public async Task<ServiceResult<Product>> UpdateAsync(ProductUpdateRequest request, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(request.Name))
            return ServiceResult<Product>.Failure("يرجى إدخال اسم الصنف.");
        if (string.IsNullOrWhiteSpace(request.Code))
            return ServiceResult<Product>.Failure("يرجى إدخال كود الصنف.");
        if (request.PurchasePrice < 0m || request.SalePrice < 0m || request.MinimumStock < 0m)
            return ServiceResult<Product>.Failure("الأسعار والحد الأدنى لا يمكن أن تكون سالبة.");

        await using var db = await _dbFactory.CreateDbContextAsync(cancellationToken);

        var product = await db.Products
            .Include(x => x.AdditionalUnits)
            .Include(x => x.Variants)
            .FirstOrDefaultAsync(x => x.Id == request.ProductId && x.StoreId == request.StoreId && !x.IsDeleted, cancellationToken);

        if (product is null)
            return ServiceResult<Product>.Failure("الصنف غير موجود.");

        var code = request.Code.Trim();
        var barcode = string.IsNullOrWhiteSpace(request.Barcode) ? null : request.Barcode.Trim();

        if (await db.Products.AnyAsync(x => x.StoreId == request.StoreId && x.Id != product.Id && !x.IsDeleted && x.Code == code, cancellationToken))
            return ServiceResult<Product>.Failure($"كود الصنف ({code}) مستخدم بالفعل.");

        var barcodeCheck = await EnsureBarcodesUniqueAsync(
            db,
            request.StoreId,
            product.Id,
            CollectAllBarcodes(barcode, request.AdditionalUnits, request.Variants),
            cancellationToken);
        if (!barcodeCheck.IsSuccess)
            return ServiceResult<Product>.Failure(barcodeCheck.ErrorMessage!);

        await using var tx = await db.Database.BeginTransactionAsync(cancellationToken);

        var newPurchase = MoneyRules.RoundCost(request.PurchasePrice);
        var newSale = MoneyRules.RoundAmount(request.SalePrice);
        var priceChanged = false;

        if (product.PurchasePrice != newPurchase)
        {
            db.ProductPriceHistories.Add(new ProductPriceHistory
            {
                StoreId = request.StoreId,
                ProductId = product.Id,
                ChangeType = "PurchasePrice",
                OldPrice = product.PurchasePrice,
                NewPrice = newPurchase,
                ChangedByUserId = _session.CurrentUserId,
                Reason = request.PriceChangeReason ?? "تعديل يدوي لبيانات الصنف"
            });
            priceChanged = true;
        }

        if (product.SalePrice != newSale)
        {
            db.ProductPriceHistories.Add(new ProductPriceHistory
            {
                StoreId = request.StoreId,
                ProductId = product.Id,
                ChangeType = "SalePrice",
                OldPrice = product.SalePrice,
                NewPrice = newSale,
                ChangedByUserId = _session.CurrentUserId,
                Reason = request.PriceChangeReason ?? "تعديل يدوي لبيانات الصنف"
            });
            priceChanged = true;
        }

        product.Name = request.Name.Trim();
        product.Code = code;
        product.Barcode = barcode;
        product.CategoryId = request.CategoryId;
        product.BaseUnitId = request.BaseUnitId;
        product.PurchasePrice = newPurchase;
        product.SalePrice = newSale;
        product.MinimumStock = MoneyRules.RoundQuantity(request.MinimumStock);
        product.Notes = string.IsNullOrWhiteSpace(request.Notes) ? null : request.Notes.Trim();
        product.ImagePath = request.ImagePath;
        product.HasVariants = request.HasVariants || (request.Variants?.Count > 0);
        product.IsActive = request.IsActive;

        // Replace additional units cleanly if provided
        if (request.AdditionalUnits is not null)
        {
            db.ProductUnits.RemoveRange(product.AdditionalUnits);
            foreach (var u in request.AdditionalUnits)
            {
                if (u.UnitId == request.BaseUnitId)
                    return ServiceResult<Product>.Failure("لا يمكن تكرار الوحدة الأساسية ضمن الوحدات الإضافية.");
                if (u.ConversionFactorToBase <= 0m)
                    return ServiceResult<Product>.Failure("معامل التحويل للوحدة الإضافية يجب أن يكون أكبر من صفر.");

                db.ProductUnits.Add(new ProductUnit
                {
                    StoreId = request.StoreId,
                    ProductId = product.Id,
                    UnitId = u.UnitId,
                    ConversionFactorToBase = MoneyRules.RoundQuantity(u.ConversionFactorToBase),
                    Barcode = string.IsNullOrWhiteSpace(u.Barcode) ? null : u.Barcode.Trim(),
                    PurchasePrice = u.PurchasePrice.HasValue ? MoneyRules.RoundCost(u.PurchasePrice.Value) : null,
                    SalePrice = u.SalePrice.HasValue ? MoneyRules.RoundAmount(u.SalePrice.Value) : null,
                    IsDefaultPurchaseUnit = u.IsDefaultPurchaseUnit,
                    IsDefaultSaleUnit = u.IsDefaultSaleUnit
                });
            }
        }

        if (request.Variants is not null)
        {
            db.ProductVariants.RemoveRange(product.Variants);
            foreach (var v in request.Variants)
            {
                if (string.IsNullOrWhiteSpace(v.VariantName)) continue;
                db.ProductVariants.Add(new ProductVariant
                {
                    StoreId = request.StoreId,
                    ProductId = product.Id,
                    VariantName = v.VariantName.Trim(),
                    Color = string.IsNullOrWhiteSpace(v.Color) ? null : v.Color.Trim(),
                    Size = string.IsNullOrWhiteSpace(v.Size) ? null : v.Size.Trim(),
                    Sku = string.IsNullOrWhiteSpace(v.Sku) ? null : v.Sku.Trim(),
                    Barcode = string.IsNullOrWhiteSpace(v.Barcode) ? null : v.Barcode.Trim(),
                    SalePriceOverride = v.SalePriceOverride.HasValue ? MoneyRules.RoundAmount(v.SalePriceOverride.Value) : null,
                    PurchasePriceOverride = v.PurchasePriceOverride.HasValue ? MoneyRules.RoundCost(v.PurchasePriceOverride.Value) : null,
                    IsActive = true
                });
            }
        }

        await db.SaveChangesAsync(cancellationToken);
        await tx.CommitAsync(cancellationToken);

        await _auditService.RecordAsync(
            priceChanged ? AuditAction.PriceChange : AuditAction.Update,
            "Product",
            priceChanged
                ? $"تم تعديل بيانات وأسعار الصنف: {product.Name} ({product.Code})"
                : $"تم تعديل بيانات الصنف: {product.Name} ({product.Code})",
            entityId: product.Id.ToString(),
            storeIdOverride: request.StoreId,
            cancellationToken: cancellationToken);

        return ServiceResult<Product>.Success(product);
    }

    public async Task<ServiceResult> DeleteOrDeactivateAsync(Guid storeId, Guid productId, CancellationToken cancellationToken = default)
    {
        await using var db = await _dbFactory.CreateDbContextAsync(cancellationToken);
        var product = await db.Products.FirstOrDefaultAsync(x => x.Id == productId && x.StoreId == storeId && !x.IsDeleted, cancellationToken);
        if (product is null)
            return ServiceResult.Failure("الصنف غير موجود.");

        var hasMovements = await db.StockMovements.AnyAsync(x => x.StoreId == storeId && x.ProductId == productId, cancellationToken);
        if (hasMovements)
        {
            // Never destroy products with historical movements — deactivate safely instead.
            product.IsActive = false;
            await db.SaveChangesAsync(cancellationToken);
            await _auditService.RecordAsync(
                AuditAction.Update,
                "Product",
                $"تم إيقاف الصنف (لوجود حركات سابقة): {product.Name}",
                entityId: product.Id.ToString(),
                storeIdOverride: storeId,
                cancellationToken: cancellationToken);
            return ServiceResult.Success();
        }

        product.IsDeleted = true;
        product.IsActive = false;
        await db.SaveChangesAsync(cancellationToken);

        await _auditService.RecordAsync(
            AuditAction.Delete,
            "Product",
            $"تم حذف الصنف: {product.Name}",
            entityId: product.Id.ToString(),
            storeIdOverride: storeId,
            cancellationToken: cancellationToken);

        return ServiceResult.Success();
    }

    public async Task<IReadOnlyList<ProductPriceHistory>> GetPriceHistoryAsync(Guid storeId, Guid productId, CancellationToken cancellationToken = default)
    {
        await using var db = await _dbFactory.CreateDbContextAsync(cancellationToken);
        return await db.ProductPriceHistories
            .AsNoTracking()
            .Where(x => x.StoreId == storeId && x.ProductId == productId)
            .OrderByDescending(x => x.ChangedAtUtc)
            .ToListAsync(cancellationToken);
    }

    public async Task<ServiceResult<string>> ExportToCsvAsync(Guid storeId, string filePath, CancellationToken cancellationToken = default)
    {
        try
        {
            var items = await GetProductsAsync(new ProductFilter(storeId, IncludeInactive: true), cancellationToken);
            var sb = new StringBuilder();
            sb.AppendLine("الكود,اسم الصنف,الباركود,التصنيف,الوحدة الأساسية,سعر الشراء,متوسط التكلفة,سعر البيع,الكمية الحالية,الحد الأدنى");

            foreach (var p in items)
            {
                sb.AppendLine(string.Join(",",
                    CsvEscape(p.Code),
                    CsvEscape(p.Name),
                    CsvEscape(p.Barcode),
                    CsvEscape(p.CategoryName),
                    CsvEscape(p.BaseUnitName),
                    p.PurchasePrice.ToString("0.####", CultureInfo.InvariantCulture),
                    p.AverageCost.ToString("0.####", CultureInfo.InvariantCulture),
                    p.SalePrice.ToString("0.##", CultureInfo.InvariantCulture),
                    p.CurrentQuantity.ToString("0.####", CultureInfo.InvariantCulture),
                    p.MinimumStock.ToString("0.####", CultureInfo.InvariantCulture)));
            }

            // UTF-8 with BOM ensures Microsoft Excel renders Arabic columns cleanly.
            var dir = Path.GetDirectoryName(filePath);
            if (!string.IsNullOrWhiteSpace(dir)) Directory.CreateDirectory(dir);
            await File.WriteAllTextAsync(filePath, sb.ToString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: true), cancellationToken);
            return ServiceResult<string>.Success(filePath);
        }
        catch (Exception ex)
        {
            return ServiceResult<string>.Failure($"فشل تصدير ملف CSV: {ex.Message}");
        }
    }

    public async Task<ServiceResult<CsvImportResult>> ImportFromCsvAsync(Guid storeId, string filePath, CancellationToken cancellationToken = default)
    {
        if (!File.Exists(filePath))
            return ServiceResult<CsvImportResult>.Failure("الملف المحدد غير موجود.");

        var errors = new List<string>();
        var imported = 0;
        var skipped = 0;

        try
        {
            var lines = await File.ReadAllLinesAsync(filePath, Encoding.UTF8, cancellationToken);
            if (lines.Length <= 1)
                return ServiceResult<CsvImportResult>.Failure("الملف فارغ أو لا يحتوي على صفوف بيانات.");

            await using var db = await _dbFactory.CreateDbContextAsync(cancellationToken);
            var existingCategories = await db.Categories.Where(x => x.StoreId == storeId && !x.IsDeleted).ToListAsync(cancellationToken);
            var existingUnits = await db.Units.Where(x => x.StoreId == storeId && !x.IsDeleted).ToListAsync(cancellationToken);
            var defaultUnit = existingUnits.FirstOrDefault(x => x.Name == "قطعة") ?? existingUnits.FirstOrDefault();

            if (defaultUnit is null)
                return ServiceResult<CsvImportResult>.Failure("لا توجد وحدات قياس معرفة في هذا المحل.");

            for (var i = 1; i < lines.Length; i++)
            {
                var line = lines[i];
                if (string.IsNullOrWhiteSpace(line)) continue;

                var cols = ParseCsvLine(line);
                if (cols.Count < 2 || string.IsNullOrWhiteSpace(cols[1]))
                {
                    skipped++;
                    errors.Add($"سطر {i + 1}: اسم الصنف مفقود.");
                    continue;
                }

                var code = cols.ElementAtOrDefault(0)?.Trim();
                var name = cols[1].Trim();
                var barcode = cols.ElementAtOrDefault(2)?.Trim();
                var categoryName = cols.ElementAtOrDefault(3)?.Trim();
                var unitName = cols.ElementAtOrDefault(4)?.Trim();

                decimal.TryParse(cols.ElementAtOrDefault(5), NumberStyles.Any, CultureInfo.InvariantCulture, out var purchasePrice);
                // Column 6 may be AverageCost (in exported CSV) when >= 10 columns exist.
                var hasAvgCol = cols.Count >= 10;
                decimal.TryParse(cols.ElementAtOrDefault(hasAvgCol ? 7 : 6), NumberStyles.Any, CultureInfo.InvariantCulture, out var salePrice);
                decimal.TryParse(cols.ElementAtOrDefault(hasAvgCol ? 8 : 7), NumberStyles.Any, CultureInfo.InvariantCulture, out var openingQty);
                decimal.TryParse(cols.ElementAtOrDefault(hasAvgCol ? 9 : 8), NumberStyles.Any, CultureInfo.InvariantCulture, out var minStock);

                Guid? catId = null;
                if (!string.IsNullOrWhiteSpace(categoryName) && categoryName != "بدون تصنيف")
                {
                    var cat = existingCategories.FirstOrDefault(c => c.Name.Equals(categoryName, StringComparison.OrdinalIgnoreCase));
                    if (cat is null)
                    {
                        cat = new Category { StoreId = storeId, Name = categoryName, IsActive = true };
                        db.Categories.Add(cat);
                        await db.SaveChangesAsync(cancellationToken);
                        existingCategories.Add(cat);
                    }
                    catId = cat.Id;
                }

                var unit = defaultUnit;
                if (!string.IsNullOrWhiteSpace(unitName))
                {
                    var foundUnit = existingUnits.FirstOrDefault(u => u.Name.Equals(unitName, StringComparison.OrdinalIgnoreCase));
                    if (foundUnit is null)
                    {
                        foundUnit = new UnitOfMeasure { StoreId = storeId, Name = unitName, IsActive = true };
                        db.Units.Add(foundUnit);
                        await db.SaveChangesAsync(cancellationToken);
                        existingUnits.Add(foundUnit);
                    }
                    unit = foundUnit;
                }

                var createRes = await CreateAsync(new ProductCreateRequest(
                    StoreId: storeId,
                    Name: name,
                    Code: code,
                    Barcode: string.IsNullOrWhiteSpace(barcode) ? null : barcode,
                    CategoryId: catId,
                    BaseUnitId: unit.Id,
                    PurchasePrice: Math.Max(0m, purchasePrice),
                    SalePrice: Math.Max(0m, salePrice),
                    MinimumStock: Math.Max(0m, minStock),
                    OpeningQuantity: Math.Max(0m, openingQty)), cancellationToken);

                if (createRes.IsSuccess)
                {
                    imported++;
                }
                else
                {
                    skipped++;
                    errors.Add($"سطر {i + 1} ({name}): {createRes.ErrorMessage}");
                }
            }

            return ServiceResult<CsvImportResult>.Success(new CsvImportResult(imported, skipped, errors));
        }
        catch (Exception ex)
        {
            return ServiceResult<CsvImportResult>.Failure($"فشل استيراد ملف CSV: {ex.Message}");
        }
    }

    private static ProductListItem MapToListItem(Product p)
    {
        var status = p.CurrentQuantity <= 0m
            ? "نفد المخزون"
            : p.CurrentQuantity <= p.MinimumStock
                ? "منخفض"
                : "متوفر";

        return new ProductListItem(
            Id: p.Id,
            ProductNumber: p.ProductNumber,
            Name: p.Name,
            Code: p.Code,
            Barcode: p.Barcode,
            CategoryId: p.CategoryId,
            CategoryName: p.Category?.Name ?? "بدون تصنيف",
            BaseUnitId: p.BaseUnitId,
            BaseUnitName: p.BaseUnit?.Name ?? "-",
            PurchasePrice: p.PurchasePrice,
            AverageCost: p.AverageCost,
            SalePrice: p.SalePrice,
            CurrentQuantity: p.CurrentQuantity,
            MinimumStock: p.MinimumStock,
            HasVariants: p.HasVariants,
            IsActive: p.IsActive,
            StockStatus: status);
    }

    private static List<string> CollectAllBarcodes(
        string? mainBarcode,
        IReadOnlyList<ProductUnitInput>? units,
        IReadOnlyList<ProductVariantInput>? variants)
    {
        var list = new List<string>();
        if (!string.IsNullOrWhiteSpace(mainBarcode)) list.Add(mainBarcode.Trim());
        if (units is not null)
        {
            list.AddRange(units.Where(u => !string.IsNullOrWhiteSpace(u.Barcode)).Select(u => u.Barcode!.Trim()));
        }
        if (variants is not null)
        {
            list.AddRange(variants.Where(v => !string.IsNullOrWhiteSpace(v.Barcode)).Select(v => v.Barcode!.Trim()));
        }
        return list;
    }

    private static async Task<ServiceResult> EnsureBarcodesUniqueAsync(
        DakkaniDbContext db,
        Guid storeId,
        Guid? excludeProductId,
        List<string> barcodes,
        CancellationToken cancellationToken)
    {
        if (barcodes.Count == 0) return ServiceResult.Success();

        // Check duplicates inside the same request payload first.
        var dupInRequest = barcodes.GroupBy(x => x, StringComparer.OrdinalIgnoreCase).FirstOrDefault(g => g.Count() > 1);
        if (dupInRequest is not null)
            return ServiceResult.Failure($"الباركود ({dupInRequest.Key}) مكرر داخل نفس الصنف.");

        foreach (var bc in barcodes)
        {
            var hitProduct = await db.Products.AnyAsync(
                x => x.StoreId == storeId && !x.IsDeleted &&
                     (!excludeProductId.HasValue || x.Id != excludeProductId.Value) &&
                     x.Barcode == bc,
                cancellationToken);
            if (hitProduct)
                return ServiceResult.Failure($"الباركود ({bc}) مستخدم بالفعل لصنف آخر.");

            var hitUnit = await db.ProductUnits.AnyAsync(
                x => x.StoreId == storeId && !x.IsDeleted &&
                     (!excludeProductId.HasValue || x.ProductId != excludeProductId.Value) &&
                     x.Barcode == bc,
                cancellationToken);
            if (hitUnit)
                return ServiceResult.Failure($"الباركود ({bc}) مستخدم بالفعل لوحدة بيع لصنف آخر.");

            var hitVariant = await db.ProductVariants.AnyAsync(
                x => x.StoreId == storeId && !x.IsDeleted &&
                     (!excludeProductId.HasValue || x.ProductId != excludeProductId.Value) &&
                     x.Barcode == bc,
                cancellationToken);
            if (hitVariant)
                return ServiceResult.Failure($"الباركود ({bc}) مستخدم بالفعل لمتغير لصنف آخر.");
        }

        return ServiceResult.Success();
    }

    private static string CsvEscape(string? value)
    {
        if (string.IsNullOrEmpty(value)) return "";
        if (value.Contains(',') || value.Contains('"') || value.Contains('\n'))
            return $"\"{value.Replace("\"", "\"\"")}\"";
        return value;
    }

    private static List<string> ParseCsvLine(string line)
    {
        var fields = new List<string>();
        var current = new StringBuilder();
        var inQuotes = false;

        for (var i = 0; i < line.Length; i++)
        {
            var c = line[i];
            if (c == '"')
            {
                if (inQuotes && i + 1 < line.Length && line[i + 1] == '"')
                {
                    current.Append('"');
                    i++;
                }
                else
                {
                    inQuotes = !inQuotes;
                }
            }
            else if (c == ',' && !inQuotes)
            {
                fields.Add(current.ToString());
                current.Clear();
            }
            else
            {
                current.Append(c);
            }
        }
        fields.Add(current.ToString());
        return fields;
    }
}
