using Dakkani.Application.Abstractions;
using Dakkani.Application.Common;
using Dakkani.Domain.Entities;
using Dakkani.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace Dakkani.Data.Services;

public sealed class CategoryService : ICategoryService
{
    private readonly IDbContextFactory<DakkaniDbContext> _dbFactory;
    private readonly IAuditService _auditService;

    public CategoryService(IDbContextFactory<DakkaniDbContext> dbFactory, IAuditService auditService)
    {
        _dbFactory = dbFactory;
        _auditService = auditService;
    }

    public async Task<IReadOnlyList<Category>> GetAllAsync(Guid storeId, CancellationToken cancellationToken = default)
    {
        await using var db = await _dbFactory.CreateDbContextAsync(cancellationToken);
        return await db.Categories
            .AsNoTracking()
            .Where(x => x.StoreId == storeId && !x.IsDeleted)
            .OrderBy(x => x.Name)
            .ToListAsync(cancellationToken);
    }

    public async Task<ServiceResult<Category>> CreateAsync(CategoryRequest request, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(request.Name))
            return ServiceResult<Category>.Failure("يرجى إدخال اسم التصنيف.");

        var trimmedName = request.Name.Trim();
        await using var db = await _dbFactory.CreateDbContextAsync(cancellationToken);

        var exists = await db.Categories.AnyAsync(
            x => x.StoreId == request.StoreId && !x.IsDeleted && x.Name.ToLower() == trimmedName.ToLower(),
            cancellationToken);
        if (exists)
            return ServiceResult<Category>.Failure("يوجد تصنيف آخر بنفس الاسم في هذا المحل.");

        var category = new Category
        {
            StoreId = request.StoreId,
            Name = trimmedName,
            Code = string.IsNullOrWhiteSpace(request.Code) ? null : request.Code.Trim(),
            Description = string.IsNullOrWhiteSpace(request.Description) ? null : request.Description.Trim(),
            ParentCategoryId = request.ParentCategoryId,
            IsActive = true
        };

        db.Categories.Add(category);
        await db.SaveChangesAsync(cancellationToken);

        await _auditService.RecordAsync(
            AuditAction.Create,
            "Category",
            $"تم إضافة تصنيف: {category.Name}",
            entityId: category.Id.ToString(),
            storeIdOverride: request.StoreId,
            cancellationToken: cancellationToken);

        return ServiceResult<Category>.Success(category);
    }

    public async Task<ServiceResult<Category>> UpdateAsync(Guid categoryId, CategoryRequest request, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(request.Name))
            return ServiceResult<Category>.Failure("يرجى إدخال اسم التصنيف.");

        var trimmedName = request.Name.Trim();
        await using var db = await _dbFactory.CreateDbContextAsync(cancellationToken);

        var category = await db.Categories
            .FirstOrDefaultAsync(x => x.Id == categoryId && x.StoreId == request.StoreId && !x.IsDeleted, cancellationToken);
        if (category is null)
            return ServiceResult<Category>.Failure("التصنيف غير موجود.");

        var duplicate = await db.Categories.AnyAsync(
            x => x.StoreId == request.StoreId && x.Id != categoryId && !x.IsDeleted && x.Name.ToLower() == trimmedName.ToLower(),
            cancellationToken);
        if (duplicate)
            return ServiceResult<Category>.Failure("يوجد تصنيف آخر بنفس الاسم.");

        if (request.ParentCategoryId == categoryId)
            return ServiceResult<Category>.Failure("لا يمكن جعل التصنيف أباً لنفسه.");

        category.Name = trimmedName;
        category.Code = string.IsNullOrWhiteSpace(request.Code) ? null : request.Code.Trim();
        category.Description = string.IsNullOrWhiteSpace(request.Description) ? null : request.Description.Trim();
        category.ParentCategoryId = request.ParentCategoryId;

        await db.SaveChangesAsync(cancellationToken);

        await _auditService.RecordAsync(
            AuditAction.Update,
            "Category",
            $"تم تعديل التصنيف: {category.Name}",
            entityId: category.Id.ToString(),
            storeIdOverride: request.StoreId,
            cancellationToken: cancellationToken);

        return ServiceResult<Category>.Success(category);
    }

    public async Task<ServiceResult> DeleteAsync(Guid storeId, Guid categoryId, CancellationToken cancellationToken = default)
    {
        await using var db = await _dbFactory.CreateDbContextAsync(cancellationToken);

        var category = await db.Categories
            .FirstOrDefaultAsync(x => x.Id == categoryId && x.StoreId == storeId && !x.IsDeleted, cancellationToken);
        if (category is null)
            return ServiceResult.Failure("التصنيف غير موجود.");

        var hasProducts = await db.Products.AnyAsync(
            x => x.StoreId == storeId && !x.IsDeleted && x.CategoryId == categoryId,
            cancellationToken);
        if (hasProducts)
            return ServiceResult.Failure("لا يمكن حذف هذا التصنيف لوجود أصناف مرتبطة به.");

        var hasChildren = await db.Categories.AnyAsync(
            x => x.StoreId == storeId && !x.IsDeleted && x.ParentCategoryId == categoryId,
            cancellationToken);
        if (hasChildren)
            return ServiceResult.Failure("لا يمكن حذف هذا التصنيف لوجود تصنيفات فرعية مرتبطة به.");

        category.IsDeleted = true;
        category.IsActive = false;
        await db.SaveChangesAsync(cancellationToken);

        await _auditService.RecordAsync(
            AuditAction.Delete,
            "Category",
            $"تم حذف التصنيف: {category.Name}",
            entityId: category.Id.ToString(),
            storeIdOverride: storeId,
            cancellationToken: cancellationToken);

        return ServiceResult.Success();
    }
}
