using Dakkani.Application.Abstractions;
using Dakkani.Application.Common;
using Dakkani.Domain.Accounting;
using Dakkani.Domain.Common;
using Dakkani.Domain.Entities;
using Dakkani.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace Dakkani.Data.Services;

/// <summary>
/// Manages all documented inventory movements, unit conversions, moving weighted average updates,
/// low-stock alerts, and transactional physical stock counts.
/// Product quantity is NEVER mutated without a corresponding StockMovement record.
/// </summary>
public sealed class InventoryService : IInventoryService
{
    private readonly IDbContextFactory<DakkaniDbContext> _dbFactory;
    private readonly ISequenceGenerator _sequenceGenerator;
    private readonly IAuditService _auditService;
    private readonly ICurrentSession _session;

    public InventoryService(
        IDbContextFactory<DakkaniDbContext> dbFactory,
        ISequenceGenerator sequenceGenerator,
        IAuditService auditService,
        ICurrentSession session)
    {
        _dbFactory = dbFactory;
        _sequenceGenerator = sequenceGenerator;
        _auditService = auditService;
        _session = session;
    }

    public async Task<ServiceResult<StockMovement>> RecordStockInAsync(StockInRequest request, CancellationToken cancellationToken = default)
    {
        if (request.Quantity <= 0m)
            return ServiceResult<StockMovement>.Failure("الكمية المدخلة يجب أن تكون أكبر من صفر.");
        if (request.UnitCostInSelectedUnit < 0m)
            return ServiceResult<StockMovement>.Failure("تكلفة الوحدة لا يمكن أن تكون سالبة.");
        if (string.IsNullOrWhiteSpace(request.Reason))
            return ServiceResult<StockMovement>.Failure("يجب كتابة سبب الحركة لتوثيقها في سجل المخزون.");

        if (request.MovementType is not (StockMovementType.OpeningBalance or StockMovementType.PurchaseIn
            or StockMovementType.ManualIn or StockMovementType.AdjustmentIn or StockMovementType.SaleReturnIn))
        {
            return ServiceResult<StockMovement>.Failure("نوع الحركة غير مناسب لعملية إدخال المخزون.");
        }

        await using var db = await _dbFactory.CreateDbContextAsync(cancellationToken);
        await using var tx = await db.Database.BeginTransactionAsync(cancellationToken);

        var product = await db.Products
            .Include(x => x.AdditionalUnits.Where(u => !u.IsDeleted))
            .FirstOrDefaultAsync(x => x.Id == request.ProductId && x.StoreId == request.StoreId && !x.IsDeleted, cancellationToken);

        if (product is null)
            return ServiceResult<StockMovement>.Failure("الصنف غير موجود.");

        var factor = ResolveConversionFactor(product, request.UnitId);
        if (!factor.IsSuccess)
            return ServiceResult<StockMovement>.Failure(factor.ErrorMessage!);

        var baseQty = MoneyRules.RoundQuantity(request.Quantity * factor.Data);
        var baseUnitCost = MoneyRules.RoundCost(request.UnitCostInSelectedUnit / factor.Data);

        var newAverageCost = MovingWeightedAverageCalculator.CalculateOnInbound(
            product.CurrentQuantity,
            product.AverageCost,
            baseQty,
            baseUnitCost);

        var newBalance = MoneyRules.RoundQuantity(product.CurrentQuantity + baseQty);

        if (product.AverageCost != newAverageCost)
        {
            db.ProductPriceHistories.Add(new ProductPriceHistory
            {
                StoreId = request.StoreId,
                ProductId = product.Id,
                ChangeType = "AverageCost",
                OldPrice = product.AverageCost,
                NewPrice = newAverageCost,
                ChangedByUserId = _session.CurrentUserId,
                Reason = request.Reason.Trim()
            });
        }

        product.CurrentQuantity = newBalance;
        product.AverageCost = newAverageCost;
        if (request.MovementType is StockMovementType.PurchaseIn or StockMovementType.OpeningBalance)
        {
            product.PurchasePrice = baseUnitCost;
        }

        var movement = new StockMovement
        {
            StoreId = request.StoreId,
            ProductId = product.Id,
            VariantId = request.VariantId,
            MovementType = request.MovementType,
            QuantityChangeBase = baseQty,
            BalanceAfterBase = newBalance,
            UnitCost = baseUnitCost,
            TotalCost = MoneyRules.RoundAmount(baseQty * baseUnitCost),
            ReferenceType = request.MovementType.ToString(),
            ReferenceNumber = request.ReferenceNumber?.Trim(),
            Reason = request.Reason.Trim(),
            UserId = _session.CurrentUserId,
            Username = _session.CurrentUsername,
            MovementDateUtc = DateTime.UtcNow
        };

        db.StockMovements.Add(movement);
        await db.SaveChangesAsync(cancellationToken);
        await tx.CommitAsync(cancellationToken);

        await _auditService.RecordAsync(
            AuditAction.StockAdjustment,
            "StockMovement",
            $"إدخال مخزون ({GetArabicMovementType(request.MovementType)}): {product.Name} +{baseQty:0.####} | المتوسط الجديد: {newAverageCost:0.####}",
            entityId: movement.Id.ToString(),
            storeIdOverride: request.StoreId,
            cancellationToken: cancellationToken);

        return ServiceResult<StockMovement>.Success(movement);
    }

    public async Task<ServiceResult<StockMovement>> RecordStockOutAsync(StockOutRequest request, CancellationToken cancellationToken = default)
    {
        if (request.Quantity <= 0m)
            return ServiceResult<StockMovement>.Failure("الكمية المخرجة يجب أن تكون أكبر من صفر.");
        if (string.IsNullOrWhiteSpace(request.Reason))
            return ServiceResult<StockMovement>.Failure("يجب كتابة سبب الحركة لتوثيقها في سجل المخزون.");

        if (request.MovementType is not (StockMovementType.ManualOut or StockMovementType.AdjustmentOut
            or StockMovementType.DamagedOrLost or StockMovementType.SaleOut or StockMovementType.PurchaseReturnOut))
        {
            return ServiceResult<StockMovement>.Failure("نوع الحركة غير مناسب لعملية إخراج المخزون.");
        }

        await using var db = await _dbFactory.CreateDbContextAsync(cancellationToken);
        await using var tx = await db.Database.BeginTransactionAsync(cancellationToken);

        var product = await db.Products
            .Include(x => x.AdditionalUnits.Where(u => !u.IsDeleted))
            .FirstOrDefaultAsync(x => x.Id == request.ProductId && x.StoreId == request.StoreId && !x.IsDeleted, cancellationToken);

        if (product is null)
            return ServiceResult<StockMovement>.Failure("الصنف غير موجود.");

        var factor = ResolveConversionFactor(product, request.UnitId);
        if (!factor.IsSuccess)
            return ServiceResult<StockMovement>.Failure(factor.ErrorMessage!);

        var baseQty = MoneyRules.RoundQuantity(request.Quantity * factor.Data);
        if (product.CurrentQuantity < baseQty)
        {
            return ServiceResult<StockMovement>.Failure(
                $"الكمية المتاحة في المخزون غير كافية للصنف ({product.Name}). المتاح: {product.CurrentQuantity:0.####}، المطلوب: {baseQty:0.####}");
        }

        var unitCost = product.AverageCost;
        var newBalance = MoneyRules.RoundQuantity(product.CurrentQuantity - baseQty);
        product.CurrentQuantity = newBalance;

        var movement = new StockMovement
        {
            StoreId = request.StoreId,
            ProductId = product.Id,
            VariantId = request.VariantId,
            MovementType = request.MovementType,
            QuantityChangeBase = -baseQty,
            BalanceAfterBase = newBalance,
            UnitCost = unitCost,
            TotalCost = MoneyRules.RoundAmount(baseQty * unitCost),
            ReferenceType = request.MovementType.ToString(),
            ReferenceNumber = request.ReferenceNumber?.Trim(),
            Reason = request.Reason.Trim(),
            UserId = _session.CurrentUserId,
            Username = _session.CurrentUsername,
            MovementDateUtc = DateTime.UtcNow
        };

        db.StockMovements.Add(movement);
        await db.SaveChangesAsync(cancellationToken);
        await tx.CommitAsync(cancellationToken);

        await _auditService.RecordAsync(
            AuditAction.StockAdjustment,
            "StockMovement",
            $"إخراج مخزون ({GetArabicMovementType(request.MovementType)}): {product.Name} -{baseQty:0.####}",
            entityId: movement.Id.ToString(),
            storeIdOverride: request.StoreId,
            cancellationToken: cancellationToken);

        return ServiceResult<StockMovement>.Success(movement);
    }

    public async Task<IReadOnlyList<StockMovementListItem>> GetMovementsAsync(StockMovementFilter filter, CancellationToken cancellationToken = default)
    {
        await using var db = await _dbFactory.CreateDbContextAsync(cancellationToken);

        var query = db.StockMovements
            .AsNoTracking()
            .Include(x => x.Product)
            .Where(x => x.StoreId == filter.StoreId);

        if (filter.ProductId.HasValue)
            query = query.Where(x => x.ProductId == filter.ProductId.Value);

        if (filter.MovementType.HasValue)
            query = query.Where(x => x.MovementType == filter.MovementType.Value);

        if (filter.FromUtc.HasValue)
            query = query.Where(x => x.MovementDateUtc >= filter.FromUtc.Value);

        if (filter.ToUtc.HasValue)
            query = query.Where(x => x.MovementDateUtc <= filter.ToUtc.Value);

        var rows = await query
            .OrderByDescending(x => x.MovementDateUtc)
            .Take(Math.Clamp(filter.MaxCount, 1, 1000))
            .ToListAsync(cancellationToken);

        return rows.Select(m => new StockMovementListItem(
            m.Id,
            m.MovementDateUtc,
            m.ProductId,
            m.Product?.Name ?? "-",
            m.Product?.Code ?? "-",
            m.MovementType,
            GetArabicMovementType(m.MovementType),
            m.QuantityChangeBase,
            m.BalanceAfterBase,
            m.UnitCost,
            m.TotalCost,
            m.Reason,
            m.ReferenceNumber,
            m.Username)).ToList();
    }

    public async Task<IReadOnlyList<ProductListItem>> GetLowStockAlertsAsync(Guid storeId, CancellationToken cancellationToken = default)
    {
        await using var db = await _dbFactory.CreateDbContextAsync(cancellationToken);
        var items = await db.Products
            .AsNoTracking()
            .Include(x => x.Category)
            .Include(x => x.BaseUnit)
            .Where(x => x.StoreId == storeId && !x.IsDeleted && x.IsActive)
            .ToListAsync(cancellationToken);

        return items
            .Where(p => p.CurrentQuantity <= p.MinimumStock)
            .OrderBy(p => p.CurrentQuantity)
            .ThenBy(p => p.Name)
            .Select(p => new ProductListItem(
                p.Id, p.ProductNumber, p.Name, p.Code, p.Barcode,
                p.CategoryId, p.Category?.Name ?? "بدون تصنيف",
                p.BaseUnitId, p.BaseUnit?.Name ?? "-",
                p.PurchasePrice, p.AverageCost, p.SalePrice,
                p.CurrentQuantity, p.MinimumStock, p.HasVariants, p.IsActive,
                p.CurrentQuantity <= 0m ? "نفد المخزون" : "منخفض"))
            .ToList();
    }

    public async Task<ServiceResult<StockCountSession>> StartStockCountAsync(Guid storeId, string? notes = null, CancellationToken cancellationToken = default)
    {
        await using var db = await _dbFactory.CreateDbContextAsync(cancellationToken);
        var products = await db.Products
            .AsNoTracking()
            .Where(x => x.StoreId == storeId && !x.IsDeleted && x.IsActive)
            .OrderBy(x => x.Name)
            .ToListAsync(cancellationToken);

        if (products.Count == 0)
            return ServiceResult<StockCountSession>.Failure("لا توجد أصناف نشطة لإجراء الجرد عليها.");

        var number = await _sequenceGenerator.NextNumberAsync(storeId, DocumentType.StockCount, cancellationToken);

        var session = new StockCountSession
        {
            StoreId = storeId,
            SessionNumber = number,
            CountDateUtc = DateTime.UtcNow,
            Status = StockCountStatus.Open,
            Notes = string.IsNullOrWhiteSpace(notes) ? null : notes.Trim(),
            UserId = _session.CurrentUserId,
            Username = _session.CurrentUsername
        };

        foreach (var p in products)
        {
            session.Lines.Add(new StockCountLine
            {
                StoreId = storeId,
                ProductId = p.Id,
                SystemQuantity = p.CurrentQuantity,
                ActualQuantity = p.CurrentQuantity,
                UnitCostAtCount = p.AverageCost
            });
        }

        db.StockCountSessions.Add(session);
        await db.SaveChangesAsync(cancellationToken);

        await _auditService.RecordAsync(
            AuditAction.Create,
            "StockCountSession",
            $"تم فتح جلسة جرد فعلي رقم {session.SessionNumber} ({products.Count} صنف)",
            entityId: session.Id.ToString(),
            storeIdOverride: storeId,
            cancellationToken: cancellationToken);

        var loaded = await GetStockCountSessionAsync(storeId, session.Id, cancellationToken);
        return ServiceResult<StockCountSession>.Success(loaded ?? session);
    }

    public async Task<StockCountSession?> GetStockCountSessionAsync(Guid storeId, Guid sessionId, CancellationToken cancellationToken = default)
    {
        await using var db = await _dbFactory.CreateDbContextAsync(cancellationToken);
        return await db.StockCountSessions
            .AsNoTracking()
            .Include(s => s.Lines)
                .ThenInclude(l => l.Product)
            .FirstOrDefaultAsync(s => s.Id == sessionId && s.StoreId == storeId && !s.IsDeleted, cancellationToken);
    }

    public async Task<IReadOnlyList<StockCountSession>> GetStockCountSessionsAsync(Guid storeId, CancellationToken cancellationToken = default)
    {
        await using var db = await _dbFactory.CreateDbContextAsync(cancellationToken);
        return await db.StockCountSessions
            .AsNoTracking()
            .Include(s => s.Lines)
            .Where(s => s.StoreId == storeId && !s.IsDeleted)
            .OrderByDescending(s => s.CountDateUtc)
            .ToListAsync(cancellationToken);
    }

    public async Task<ServiceResult> SaveStockCountLinesAsync(
        Guid storeId,
        Guid sessionId,
        IReadOnlyList<StockCountLineInput> lines,
        CancellationToken cancellationToken = default)
    {
        await using var db = await _dbFactory.CreateDbContextAsync(cancellationToken);
        var session = await db.StockCountSessions
            .Include(s => s.Lines)
            .FirstOrDefaultAsync(s => s.Id == sessionId && s.StoreId == storeId && !s.IsDeleted, cancellationToken);

        if (session is null)
            return ServiceResult.Failure("جلسة الجرد غير موجودة.");
        if (session.Status != StockCountStatus.Open)
            return ServiceResult.Failure("لا يمكن تعديل جلسة جرد مكتملة أو ملغاة.");

        foreach (var input in lines)
        {
            if (input.ActualQuantity < 0m)
                return ServiceResult.Failure("الكمية الفعلية لا يمكن أن تكون سالبة.");

            var line = session.Lines.FirstOrDefault(l => l.ProductId == input.ProductId && l.VariantId == input.VariantId);
            if (line is not null)
            {
                line.ActualQuantity = MoneyRules.RoundQuantity(input.ActualQuantity);
                line.Notes = string.IsNullOrWhiteSpace(input.Notes) ? null : input.Notes.Trim();
            }
        }

        await db.SaveChangesAsync(cancellationToken);
        return ServiceResult.Success();
    }

    public async Task<ServiceResult<StockCountSession>> CompleteStockCountAsync(
        Guid storeId,
        Guid sessionId,
        CancellationToken cancellationToken = default)
    {
        await using var db = await _dbFactory.CreateDbContextAsync(cancellationToken);
        await using var tx = await db.Database.BeginTransactionAsync(cancellationToken);

        var session = await db.StockCountSessions
            .Include(s => s.Lines)
            .FirstOrDefaultAsync(s => s.Id == sessionId && s.StoreId == storeId && !s.IsDeleted, cancellationToken);

        if (session is null)
            return ServiceResult<StockCountSession>.Failure("جلسة الجرد غير موجودة.");
        if (session.Status != StockCountStatus.Open)
            return ServiceResult<StockCountSession>.Failure("هذه الجلسة معتمدة مسبقاً.");

        var adjustedCount = 0;
        foreach (var line in session.Lines)
        {
            var product = await db.Products.FirstOrDefaultAsync(x => x.Id == line.ProductId && x.StoreId == storeId, cancellationToken);
            if (product is null) continue;

            // Refresh system snapshot before computing variance so concurrent movements aren't silently lost.
            var diff = MoneyRules.RoundQuantity(line.ActualQuantity - product.CurrentQuantity);
            line.SystemQuantity = product.CurrentQuantity;
            line.UnitCostAtCount = product.AverageCost;

            if (diff == 0m) continue;

            product.CurrentQuantity = MoneyRules.RoundQuantity(line.ActualQuantity);
            db.StockMovements.Add(new StockMovement
            {
                StoreId = storeId,
                ProductId = product.Id,
                VariantId = line.VariantId,
                MovementType = StockMovementType.InventoryCountAdjustment,
                QuantityChangeBase = diff,
                BalanceAfterBase = product.CurrentQuantity,
                UnitCost = product.AverageCost,
                TotalCost = MoneyRules.RoundAmount(diff * product.AverageCost),
                ReferenceType = "StockCountSession",
                ReferenceId = session.Id,
                ReferenceNumber = session.SessionNumber,
                Reason = string.IsNullOrWhiteSpace(line.Notes)
                    ? $"تسوية جرد فعلي — جلسة {session.SessionNumber}"
                    : line.Notes!,
                UserId = _session.CurrentUserId,
                Username = _session.CurrentUsername,
                MovementDateUtc = DateTime.UtcNow
            });
            adjustedCount++;
        }

        session.Status = StockCountStatus.Completed;
        session.CompletedAtUtc = DateTime.UtcNow;

        await db.SaveChangesAsync(cancellationToken);
        await tx.CommitAsync(cancellationToken);

        await _auditService.RecordAsync(
            AuditAction.StockAdjustment,
            "StockCountSession",
            $"تم اعتماد جلسة الجرد {session.SessionNumber} وتوثيق {adjustedCount} تسوية مخزنية.",
            entityId: session.Id.ToString(),
            storeIdOverride: storeId,
            cancellationToken: cancellationToken);

        var loaded = await GetStockCountSessionAsync(storeId, session.Id, cancellationToken);
        return ServiceResult<StockCountSession>.Success(loaded ?? session);
    }

    private static ServiceResult<decimal> ResolveConversionFactor(Product product, Guid? selectedUnitId)
    {
        if (!selectedUnitId.HasValue || selectedUnitId.Value == product.BaseUnitId)
            return ServiceResult<decimal>.Success(1m);

        var unit = product.AdditionalUnits.FirstOrDefault(u => u.UnitId == selectedUnitId.Value && !u.IsDeleted);
        if (unit is null)
            return ServiceResult<decimal>.Failure("الوحدة المحددة غير معرفة لهذا الصنف.");
        if (unit.ConversionFactorToBase <= 0m)
            return ServiceResult<decimal>.Failure("معامل تحويل الوحدة غير صالح.");

        return ServiceResult<decimal>.Success(unit.ConversionFactorToBase);
    }

    public static string GetArabicMovementType(StockMovementType type) => type switch
    {
        StockMovementType.OpeningBalance => "رصيد افتتاحي",
        StockMovementType.PurchaseIn => "مشتريات (دخول)",
        StockMovementType.SaleOut => "مبيعات (خروج)",
        StockMovementType.SaleReturnIn => "مرتجع بيع (دخول)",
        StockMovementType.PurchaseReturnOut => "مرتجع شراء (خروج)",
        StockMovementType.AdjustmentIn => "تسوية زيادة",
        StockMovementType.AdjustmentOut => "تسوية نقص",
        StockMovementType.DamagedOrLost => "تالف / مفقود",
        StockMovementType.InventoryCountAdjustment => "تسوية جرد فعلي",
        StockMovementType.ManualIn => "إدخال يدوي",
        StockMovementType.ManualOut => "إخراج يدوي",
        _ => type.ToString()
    };
}
