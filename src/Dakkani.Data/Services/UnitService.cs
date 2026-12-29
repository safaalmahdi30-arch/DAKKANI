using Dakkani.Application.Abstractions;
using Dakkani.Application.Common;
using Dakkani.Domain.Entities;
using Dakkani.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace Dakkani.Data.Services;

public sealed class UnitService : IUnitService
{
    private readonly IDbContextFactory<DakkaniDbContext> _dbFactory;
    private readonly IAuditService _auditService;

    public UnitService(IDbContextFactory<DakkaniDbContext> dbFactory, IAuditService auditService)
    {
        _dbFactory = dbFactory;
        _auditService = auditService;
    }

    public async Task<IReadOnlyList<UnitOfMeasure>> GetAllAsync(Guid storeId, CancellationToken cancellationToken = default)
    {
        await using var db = await _dbFactory.CreateDbContextAsync(cancellationToken);
        return await db.Units
            .AsNoTracking()
            .Where(x => x.StoreId == storeId && !x.IsDeleted)
            .OrderByDescending(x => x.IsSystemDefault)
            .ThenBy(x => x.Name)
            .ToListAsync(cancellationToken);
    }

    public async Task<ServiceResult<UnitOfMeasure>> CreateAsync(UnitRequest request, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(request.Name))
            return ServiceResult<UnitOfMeasure>.Failure("يرجى إدخال اسم الوحدة.");

        var trimmedName = request.Name.Trim();
        await using var db = await _dbFactory.CreateDbContextAsync(cancellationToken);

        var exists = await db.Units.AnyAsync(
            x => x.StoreId == request.StoreId && !x.IsDeleted && x.Name.ToLower() == trimmedName.ToLower(),
            cancellationToken);
        if (exists)
            return ServiceResult<UnitOfMeasure>.Failure("توجد وحدة أخرى بنفس الاسم في هذا المحل.");

        var unit = new UnitOfMeasure
        {
            StoreId = request.StoreId,
            Name = trimmedName,
            Symbol = string.IsNullOrWhiteSpace(request.Symbol) ? null : request.Symbol.Trim(),
            IsSystemDefault = false,
            IsActive = true
        };

        db.Units.Add(unit);
        await db.SaveChangesAsync(cancellationToken);

        await _auditService.RecordAsync(
            AuditAction.Create,
            "UnitOfMeasure",
            $"تم إضافة وحدة قياس: {unit.Name}",
            entityId: unit.Id.ToString(),
            storeIdOverride: request.StoreId,
            cancellationToken: cancellationToken);

        return ServiceResult<UnitOfMeasure>.Success(unit);
    }

    public async Task<ServiceResult<UnitOfMeasure>> UpdateAsync(Guid unitId, UnitRequest request, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(request.Name))
            return ServiceResult<UnitOfMeasure>.Failure("يرجى إدخال اسم الوحدة.");

        var trimmedName = request.Name.Trim();
        await using var db = await _dbFactory.CreateDbContextAsync(cancellationToken);

        var unit = await db.Units
            .FirstOrDefaultAsync(x => x.Id == unitId && x.StoreId == request.StoreId && !x.IsDeleted, cancellationToken);
        if (unit is null)
            return ServiceResult<UnitOfMeasure>.Failure("الوحدة غير موجودة.");

        var duplicate = await db.Units.AnyAsync(
            x => x.StoreId == request.StoreId && x.Id != unitId && !x.IsDeleted && x.Name.ToLower() == trimmedName.ToLower(),
            cancellationToken);
        if (duplicate)
            return ServiceResult<UnitOfMeasure>.Failure("توجد وحدة أخرى بنفس الاسم.");

        unit.Name = trimmedName;
        unit.Symbol = string.IsNullOrWhiteSpace(request.Symbol) ? null : request.Symbol.Trim();
        await db.SaveChangesAsync(cancellationToken);

        await _auditService.RecordAsync(
            AuditAction.Update,
            "UnitOfMeasure",
            $"تم تعديل وحدة القياس: {unit.Name}",
            entityId: unit.Id.ToString(),
            storeIdOverride: request.StoreId,
            cancellationToken: cancellationToken);

        return ServiceResult<UnitOfMeasure>.Success(unit);
    }

    public async Task<ServiceResult> DeleteAsync(Guid storeId, Guid unitId, CancellationToken cancellationToken = default)
    {
        await using var db = await _dbFactory.CreateDbContextAsync(cancellationToken);

        var unit = await db.Units
            .FirstOrDefaultAsync(x => x.Id == unitId && x.StoreId == storeId && !x.IsDeleted, cancellationToken);
        if (unit is null)
            return ServiceResult.Failure("الوحدة غير موجودة.");

        var usedAsBase = await db.Products.AnyAsync(
            x => x.StoreId == storeId && !x.IsDeleted && x.BaseUnitId == unitId,
            cancellationToken);
        if (usedAsBase)
            return ServiceResult.Failure("لا يمكن حذف هذه الوحدة لأنها وحدة أساسية لصنف أو أكثر.");

        var usedAsAdditional = await db.ProductUnits.AnyAsync(
            x => x.StoreId == storeId && !x.IsDeleted && x.UnitId == unitId,
            cancellationToken);
        if (usedAsAdditional)
            return ServiceResult.Failure("لا يمكن حذف هذه الوحدة لأنها مرتبطة بوحدات بيع إضافية.");

        unit.IsDeleted = true;
        unit.IsActive = false;
        await db.SaveChangesAsync(cancellationToken);

        await _auditService.RecordAsync(
            AuditAction.Delete,
            "UnitOfMeasure",
            $"تم حذف وحدة القياس: {unit.Name}",
            entityId: unit.Id.ToString(),
            storeIdOverride: storeId,
            cancellationToken: cancellationToken);

        return ServiceResult.Success();
    }
}
