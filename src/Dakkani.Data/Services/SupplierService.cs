using Dakkani.Application.Abstractions;
using Dakkani.Application.Common;
using Dakkani.Domain.Common;
using Dakkani.Domain.Entities;
using Dakkani.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace Dakkani.Data.Services;

public sealed class SupplierService : ISupplierService
{
    private readonly IDbContextFactory<DakkaniDbContext> _dbFactory;
    private readonly ISequenceGenerator _sequenceGenerator;
    private readonly IAuditService _auditService;
    private readonly ICurrentSession _session;

    public SupplierService(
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

    public async Task<IReadOnlyList<Supplier>> GetAllAsync(Guid storeId, string? search = null, CancellationToken cancellationToken = default)
    {
        await using var db = await _dbFactory.CreateDbContextAsync(cancellationToken);
        var q = db.Suppliers.AsNoTracking().Where(x => x.StoreId == storeId && !x.IsDeleted);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim().ToLowerInvariant();
            q = q.Where(x => x.Name.ToLower().Contains(term) || (x.Phone != null && x.Phone.Contains(term)));
        }
        return await q.OrderBy(x => x.Name).ToListAsync(cancellationToken);
    }

    public async Task<Supplier?> GetByIdAsync(Guid storeId, Guid supplierId, CancellationToken cancellationToken = default)
    {
        await using var db = await _dbFactory.CreateDbContextAsync(cancellationToken);
        return await db.Suppliers.AsNoTracking()
            .FirstOrDefaultAsync(x => x.StoreId == storeId && x.Id == supplierId && !x.IsDeleted, cancellationToken);
    }

    public async Task<ServiceResult<Supplier>> CreateAsync(PartyCreateRequest request, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(request.Name))
            return ServiceResult<Supplier>.Failure("يرجى إدخال اسم المورد.");
        if (request.OpeningBalance < 0m)
            return ServiceResult<Supplier>.Failure("الرصيد الافتتاحي لا يمكن أن يكون سالباً.");

        await using var db = await _dbFactory.CreateDbContextAsync(cancellationToken);
        await using var tx = await db.Database.BeginTransactionAsync(cancellationToken);

        var nextNo = (await db.Suppliers.Where(x => x.StoreId == request.StoreId)
            .Select(x => (int?)x.SupplierNumber).MaxAsync(cancellationToken) ?? 0) + 1;

        var opening = MoneyRules.RoundAmount(request.OpeningBalance);
        var supplier = new Supplier
        {
            StoreId = request.StoreId,
            SupplierNumber = nextNo,
            Name = request.Name.Trim(),
            Phone = request.Phone?.Trim(),
            Address = request.Address?.Trim(),
            OpeningBalance = opening,
            CurrentBalance = opening,
            Notes = request.Notes?.Trim(),
            IsActive = true
        };

        db.Suppliers.Add(supplier);

        if (opening > 0m)
        {
            db.SupplierLedgerEntries.Add(new SupplierLedgerEntry
            {
                StoreId = request.StoreId,
                SupplierId = supplier.Id,
                TransactionType = PartyTransactionType.OpeningBalance,
                TransactionDateUtc = DateTime.UtcNow,
                Credit = opening,
                Debit = 0m,
                BalanceAfter = opening,
                ReferenceType = "SupplierOpening",
                ReferenceId = supplier.Id,
                ReferenceNumber = $"S-{nextNo:D4}",
                Description = "رصيد افتتاحي دائن للمورد",
                UserId = _session.CurrentUserId,
                Username = _session.CurrentUsername
            });

            var jrnNo = await SequenceGenerator.NextNumberInContextAsync(db, request.StoreId, DocumentType.JournalEntry, cancellationToken);
            await JournalPostingHelper.PostEntryAsync(
                db, request.StoreId, jrnNo, $"رصيد افتتاحي للمورد: {supplier.Name}",
                "SupplierOpening", supplier.Id, $"S-{nextNo:D4}", _session.CurrentUserId, _session.CurrentUsername,
                [
                    (JournalPostingHelper.CapitalCode, opening, 0m, "رصيد افتتاحي"),
                    (JournalPostingHelper.AccountsPayableCode, 0m, opening, supplier.Name)
                ], cancellationToken: cancellationToken);
        }

        await db.SaveChangesAsync(cancellationToken);
        await tx.CommitAsync(cancellationToken);

        await _auditService.RecordAsync(AuditAction.Create, "Supplier", $"تم إضافة المورد: {supplier.Name}",
            entityId: supplier.Id.ToString(), storeIdOverride: request.StoreId, cancellationToken: cancellationToken);

        return ServiceResult<Supplier>.Success(supplier);
    }

    public async Task<ServiceResult<Supplier>> UpdateAsync(PartyUpdateRequest request, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(request.Name))
            return ServiceResult<Supplier>.Failure("يرجى إدخال اسم المورد.");

        await using var db = await _dbFactory.CreateDbContextAsync(cancellationToken);
        var supplier = await db.Suppliers.FirstOrDefaultAsync(x => x.StoreId == request.StoreId && x.Id == request.PartyId && !x.IsDeleted, cancellationToken);
        if (supplier is null)
            return ServiceResult<Supplier>.Failure("المورد غير موجود.");

        supplier.Name = request.Name.Trim();
        supplier.Phone = request.Phone?.Trim();
        supplier.Address = request.Address?.Trim();
        supplier.Notes = request.Notes?.Trim();
        supplier.IsActive = request.IsActive;

        await db.SaveChangesAsync(cancellationToken);
        return ServiceResult<Supplier>.Success(supplier);
    }

    public async Task<ServiceResult<CashTransaction>> PaySupplierAsync(PartyPaymentRequest request, CancellationToken cancellationToken = default)
    {
        if (request.Amount <= 0m)
            return ServiceResult<CashTransaction>.Failure("مبلغ السداد يجب أن يكون أكبر من صفر.");

        var amount = MoneyRules.RoundAmount(request.Amount);
        await using var db = await _dbFactory.CreateDbContextAsync(cancellationToken);

        if (!string.IsNullOrWhiteSpace(request.IdempotencyKey))
        {
            var existing = await db.CashTransactions.AsNoTracking()
                .FirstOrDefaultAsync(x => x.StoreId == request.StoreId && x.IdempotencyKey == request.IdempotencyKey, cancellationToken);
            if (existing is not null) return ServiceResult<CashTransaction>.Success(existing);
        }

        await using var tx = await db.Database.BeginTransactionAsync(cancellationToken);

        var supplier = await db.Suppliers.FirstOrDefaultAsync(x => x.StoreId == request.StoreId && x.Id == request.PartyId && !x.IsDeleted, cancellationToken);
        if (supplier is null)
            return ServiceResult<CashTransaction>.Failure("المورد غير موجود.");
        if (amount > supplier.CurrentBalance)
            return ServiceResult<CashTransaction>.Failure($"المبلغ أكبر من مستحق المورد الحالي ({MoneyRules.Format(supplier.CurrentBalance)}).");

        var cashBox = await JournalPostingHelper.GetOrThrowCashBoxAsync(db, request.StoreId, request.CashBoxId, cancellationToken);
        if (cashBox.CurrentBalance < amount)
            return ServiceResult<CashTransaction>.Failure($"رصيد الصندوق غير كافٍ ({MoneyRules.Format(cashBox.CurrentBalance)}).");

        var payNo = await SequenceGenerator.NextNumberInContextAsync(db, request.StoreId, DocumentType.SupplierPayment, cancellationToken);
        var jrnNo = await SequenceGenerator.NextNumberInContextAsync(db, request.StoreId, DocumentType.JournalEntry, cancellationToken);

        supplier.TotalPayments = MoneyRules.RoundAmount(supplier.TotalPayments + amount);
        supplier.CurrentBalance = MoneyRules.RoundAmount(supplier.CurrentBalance - amount);
        cashBox.CurrentBalance = MoneyRules.RoundAmount(cashBox.CurrentBalance - amount);

        var desc = string.IsNullOrWhiteSpace(request.Notes) ? $"سداد مستحق للمورد: {supplier.Name}" : request.Notes.Trim();

        db.SupplierLedgerEntries.Add(new SupplierLedgerEntry
        {
            StoreId = request.StoreId,
            SupplierId = supplier.Id,
            TransactionType = PartyTransactionType.Payment,
            TransactionDateUtc = DateTime.UtcNow,
            Credit = 0m,
            Debit = amount,
            BalanceAfter = supplier.CurrentBalance,
            ReferenceType = "SupplierPayment",
            ReferenceNumber = payNo,
            Description = desc,
            UserId = _session.CurrentUserId,
            Username = _session.CurrentUsername
        });

        var cashTx = new CashTransaction
        {
            StoreId = request.StoreId,
            TransactionNumber = payNo,
            CashBoxId = cashBox.Id,
            TransactionType = CashTransactionType.SupplierPayment,
            Direction = CashDirection.Out,
            Amount = amount,
            BalanceAfter = cashBox.CurrentBalance,
            TransactionDateUtc = DateTime.UtcNow,
            ReferenceType = "SupplierPayment",
            ReferenceId = supplier.Id,
            ReferenceNumber = payNo,
            Description = desc,
            IdempotencyKey = request.IdempotencyKey,
            UserId = _session.CurrentUserId,
            Username = _session.CurrentUsername
        };
        db.CashTransactions.Add(cashTx);

        await JournalPostingHelper.PostEntryAsync(
            db, request.StoreId, jrnNo, desc,
            "SupplierPayment", supplier.Id, payNo, _session.CurrentUserId, _session.CurrentUsername,
            [
                (JournalPostingHelper.AccountsPayableCode, amount, 0m, supplier.Name),
                (JournalPostingHelper.CashCode, 0m, amount, desc)
            ], cancellationToken: cancellationToken);

        await db.SaveChangesAsync(cancellationToken);
        await tx.CommitAsync(cancellationToken);

        await _auditService.RecordAsync(AuditAction.Create, "SupplierPayment",
            $"{desc} — المبلغ: {MoneyRules.Format(amount)} | المتبقي: {MoneyRules.Format(supplier.CurrentBalance)}",
            entityId: cashTx.Id.ToString(), storeIdOverride: request.StoreId, cancellationToken: cancellationToken);

        return ServiceResult<CashTransaction>.Success(cashTx);
    }

    public async Task<IReadOnlyList<PartyStatementItem>> GetStatementAsync(Guid storeId, Guid supplierId, CancellationToken cancellationToken = default)
    {
        await using var db = await _dbFactory.CreateDbContextAsync(cancellationToken);
        var entries = await db.SupplierLedgerEntries
            .AsNoTracking()
            .Where(x => x.StoreId == storeId && x.SupplierId == supplierId)
            .OrderBy(x => x.TransactionDateUtc)
            .ToListAsync(cancellationToken);

        return entries.Select(e => new PartyStatementItem(
            e.TransactionDateUtc,
            JournalPostingHelper.GetArabicPartyTxType(e.TransactionType),
            e.ReferenceNumber,
            e.Description,
            e.Debit,
            e.Credit,
            e.BalanceAfter,
            e.Username)).ToList();
    }
}
