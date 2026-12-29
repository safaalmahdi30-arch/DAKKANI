using Dakkani.Application.Abstractions;
using Dakkani.Application.Common;
using Dakkani.Domain.Entities;
using Dakkani.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace Dakkani.Data.Services;

public sealed class StoreService : IStoreService
{
    private readonly IDbContextFactory<DakkaniDbContext> _dbFactory;
    private readonly IAuditService _auditService;
    private readonly ICurrentSession _session;

    public StoreService(
        IDbContextFactory<DakkaniDbContext> dbFactory,
        IAuditService auditService,
        ICurrentSession session)
    {
        _dbFactory = dbFactory;
        _auditService = auditService;
        _session = session;
    }

    public async Task<IReadOnlyList<Store>> GetActiveStoresAsync(CancellationToken cancellationToken = default)
    {
        await using var db = await _dbFactory.CreateDbContextAsync(cancellationToken);
        return await db.Stores
            .AsNoTracking()
            .Where(x => !x.IsDeleted && x.IsActive)
            .OrderByDescending(x => x.IsDefault)
            .ThenBy(x => x.Name)
            .ToListAsync(cancellationToken);
    }

    public async Task<Store?> GetByIdAsync(Guid storeId, CancellationToken cancellationToken = default)
    {
        await using var db = await _dbFactory.CreateDbContextAsync(cancellationToken);
        return await db.Stores
            .AsNoTracking()
            .FirstOrDefaultAsync(x => x.Id == storeId && !x.IsDeleted, cancellationToken);
    }

    public async Task<ServiceResult<Store>> CreateStoreAsync(
        string name,
        string? phone,
        string? address,
        string currencySymbol = "ر.ي",
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(name))
            return ServiceResult<Store>.Failure("يرجى إدخال اسم المحل.");

        await using var db = await _dbFactory.CreateDbContextAsync(cancellationToken);
        var existingCount = await db.Stores.CountAsync(cancellationToken);

        var store = new Store
        {
            Code = $"STR-{existingCount + 1:D3}",
            Name = name.Trim(),
            Phone = phone?.Trim(),
            Address = address?.Trim(),
            CurrencySymbol = string.IsNullOrWhiteSpace(currencySymbol) ? "ر.ي" : currencySymbol.Trim(),
            IsDefault = existingCount == 0,
            IsActive = true
        };

        db.Stores.Add(store);
        await db.SaveChangesAsync(cancellationToken);

        await SeedStoreDefaultsAsync(store.Id, cancellationToken);

        await _auditService.RecordAsync(
            AuditAction.StoreCreate,
            "Store",
            $"تم إنشاء ملف محل مستقل: {store.Name} ({store.Code})",
            entityId: store.Id.ToString(),
            storeIdOverride: store.Id,
            cancellationToken: cancellationToken);

        return ServiceResult<Store>.Success(store);
    }

    public async Task<ServiceResult<Store>> UpdateStoreAsync(
        StoreUpdateRequest request,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(request.Name))
            return ServiceResult<Store>.Failure("اسم المحل مطلوب ولا يمكن تركه فارغاً.");

        await using var db = await _dbFactory.CreateDbContextAsync(cancellationToken);
        var store = await db.Stores.FirstOrDefaultAsync(x => x.Id == request.StoreId && !x.IsDeleted, cancellationToken);
        if (store is null)
            return ServiceResult<Store>.Failure("ملف المحل غير موجود.");

        store.Name = request.Name.Trim();
        store.Slogan = string.IsNullOrWhiteSpace(request.Slogan) ? "تجارتك بين يديك" : request.Slogan.Trim();
        store.Phone = request.Phone?.Trim();
        store.Address = request.Address?.Trim();
        store.InvoiceHeaderText = request.InvoiceHeaderText?.Trim();
        store.InvoiceFooterText = request.InvoiceFooterText?.Trim();
        store.ThermalPaperWidthMm = request.ThermalPaperWidthMm is 58 or 80 ? request.ThermalPaperWidthMm : 80;
        store.ThemeMode = request.ThemeMode;
        store.AutoBackupEnabled = request.AutoBackupEnabled;
        store.BackupFolderPath = request.BackupFolderPath?.Trim();
        store.MaxBackupCount = Math.Clamp(request.MaxBackupCount, 3, 100);

        await db.SaveChangesAsync(cancellationToken);

        if (_session.CurrentStoreId == store.Id)
        {
            _session.SetStore(store);
        }

        await _auditService.RecordAsync(
            AuditAction.SettingsChange,
            "Store",
            $"تم تحديث إعدادات المحل: {store.Name}",
            entityId: store.Id.ToString(),
            storeIdOverride: store.Id,
            cancellationToken: cancellationToken);

        return ServiceResult<Store>.Success(store);
    }

    public async Task SeedStoreDefaultsAsync(Guid storeId, CancellationToken cancellationToken = default)
    {
        await using var db = await _dbFactory.CreateDbContextAsync(cancellationToken);

        // 1. Default CashBox
        if (!await db.CashBoxes.AnyAsync(x => x.StoreId == storeId, cancellationToken))
        {
            db.CashBoxes.Add(new CashBox
            {
                StoreId = storeId,
                Name = "الصندوق الرئيسي",
                OpeningBalance = 0m,
                CurrentBalance = 0m,
                IsDefault = true,
                IsActive = true
            });
        }

        // 2. Default Units of Measure
        if (!await db.Units.AnyAsync(x => x.StoreId == storeId, cancellationToken))
        {
            var defaultUnits = new (string Name, string Symbol)[]
            {
                ("قطعة", "ق"),
                ("علبة", "ع"),
                ("كرتون", "ك"),
                ("كيلو", "كجم"),
                ("جرام", "جم"),
                ("لتر", "ل"),
                ("متر", "م"),
                ("درزن", "درز")
            };
            foreach (var (uName, symbol) in defaultUnits)
            {
                db.Units.Add(new UnitOfMeasure
                {
                    StoreId = storeId,
                    Name = uName,
                    Symbol = symbol,
                    IsSystemDefault = true
                });
            }
        }

        // 3. Default Expense Categories
        if (!await db.ExpenseCategories.AnyAsync(x => x.StoreId == storeId, cancellationToken))
        {
            var categories = new[]
            {
                "الإيجار", "الكهرباء", "المياه", "الرواتب",
                "النقل", "الصيانة", "الاتصالات", "الضيافة", "مصروفات أخرى"
            };
            foreach (var cat in categories)
            {
                db.ExpenseCategories.Add(new ExpenseCategory
                {
                    StoreId = storeId,
                    Name = cat,
                    IsSystemDefault = true
                });
            }
        }

        // 4. Default Chart of Accounts
        if (!await db.Accounts.AnyAsync(x => x.StoreId == storeId, cancellationToken))
        {
            var accounts = new (string Code, string Name, LedgerAccountType Type)[]
            {
                ("1010", "الصندوق والخزينة", LedgerAccountType.Asset),
                ("1100", "الذمم المدينة (الزبائن)", LedgerAccountType.Asset),
                ("1200", "المخزون", LedgerAccountType.Asset),
                ("2010", "الذمم الدائنة (الموردون)", LedgerAccountType.Liability),
                ("3010", "رأس المال", LedgerAccountType.Equity),
                ("4010", "إيرادات المبيعات", LedgerAccountType.Revenue),
                ("4020", "مرتجعات ومسموحات المبيعات", LedgerAccountType.Revenue),
                ("5010", "تكلفة البضاعة المباعة", LedgerAccountType.CostOfGoodsSold),
                ("6010", "المصروفات التشغيلية", LedgerAccountType.Expense)
            };
            foreach (var (code, aName, type) in accounts)
            {
                db.Accounts.Add(new Account
                {
                    StoreId = storeId,
                    Code = code,
                    Name = aName,
                    AccountType = type,
                    IsSystemAccount = true
                });
            }
        }

        // 5. Document Numbering Sequences
        var existingSeqTypes = await db.DocumentSequences
            .Where(x => x.StoreId == storeId)
            .Select(x => x.DocumentType)
            .ToListAsync(cancellationToken);

        foreach (DocumentType docType in Enum.GetValues<DocumentType>())
        {
            if (!existingSeqTypes.Contains(docType))
            {
                db.DocumentSequences.Add(new DocumentSequence
                {
                    StoreId = storeId,
                    DocumentType = docType,
                    Prefix = SequenceGenerator.GetDefaultPrefix(docType),
                    LastNumber = 0
                });
            }
        }

        await db.SaveChangesAsync(cancellationToken);
    }
}
