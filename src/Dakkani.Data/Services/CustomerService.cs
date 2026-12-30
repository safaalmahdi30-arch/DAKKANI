using Dakkani.Application.Abstractions;
using Dakkani.Application.Common;
using Dakkani.Domain.Common;
using Dakkani.Domain.Entities;
using Dakkani.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace Dakkani.Data.Services;

public sealed class CustomerService : ICustomerService
{
    private readonly IDbContextFactory<DakkaniDbContext> _dbFactory;
    private readonly ISequenceGenerator _sequenceGenerator;
    private readonly IAuditService _auditService;
    private readonly ICurrentSession _session;

    public CustomerService(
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

    public async Task<IReadOnlyList<Customer>> GetAllAsync(Guid storeId, string? search = null, CancellationToken cancellationToken = default)
    {
        await using var db = await _dbFactory.CreateDbContextAsync(cancellationToken);
        var q = db.Customers.AsNoTracking().Where(x => x.StoreId == storeId && !x.IsDeleted);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim().ToLowerInvariant();
            q = q.Where(x => x.Name.ToLower().Contains(term) || (x.Phone != null && x.Phone.Contains(term)));
        }
        return await q.OrderBy(x => x.Name).ToListAsync(cancellationToken);
    }

    public async Task<Customer?> GetByIdAsync(Guid storeId, Guid customerId, CancellationToken cancellationToken = default)
    {
        await using var db = await _dbFactory.CreateDbContextAsync(cancellationToken);
        return await db.Customers.AsNoTracking()
            .FirstOrDefaultAsync(x => x.StoreId == storeId && x.Id == customerId && !x.IsDeleted, cancellationToken);
    }

    public async Task<ServiceResult<Customer>> CreateAsync(PartyCreateRequest request, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(request.Name))
            return ServiceResult<Customer>.Failure("يرجى إدخال اسم الزبون.");
        if (request.OpeningBalance < 0m)
            return ServiceResult<Customer>.Failure("الرصيد الافتتاحي لا يمكن أن يكون سالباً.");

        await using var db = await _dbFactory.CreateDbContextAsync(cancellationToken);
        await using var tx = await db.Database.BeginTransactionAsync(cancellationToken);

        var nextNo = (await db.Customers.Where(x => x.StoreId == request.StoreId)
            .Select(x => (int?)x.CustomerNumber).MaxAsync(cancellationToken) ?? 0) + 1;

        var opening = MoneyRules.RoundAmount(request.OpeningBalance);
        var customer = new Customer
        {
            StoreId = request.StoreId,
            CustomerNumber = nextNo,
            Name = request.Name.Trim(),
            Phone = request.Phone?.Trim(),
            Address = request.Address?.Trim(),
            OpeningBalance = opening,
            CurrentBalance = opening,
            CreditLimit = request.CreditLimit.HasValue ? MoneyRules.RoundAmount(request.CreditLimit.Value) : null,
            Notes = request.Notes?.Trim(),
            IsActive = true
        };

        db.Customers.Add(customer);

        if (opening > 0m)
        {
            db.CustomerLedgerEntries.Add(new CustomerLedgerEntry
            {
                StoreId = request.StoreId,
                CustomerId = customer.Id,
                TransactionType = PartyTransactionType.OpeningBalance,
                TransactionDateUtc = DateTime.UtcNow,
                Debit = opening,
                Credit = 0m,
                BalanceAfter = opening,
                ReferenceType = "CustomerOpening",
                ReferenceId = customer.Id,
                ReferenceNumber = $"C-{nextNo:D4}",
                Description = "رصيد افتتاحي مدين",
                UserId = _session.CurrentUserId,
                Username = _session.CurrentUsername
            });

            var jrnNo = await SequenceGenerator.NextNumberInContextAsync(db, request.StoreId, DocumentType.JournalEntry, cancellationToken);
            await JournalPostingHelper.PostEntryAsync(
                db, request.StoreId, jrnNo, $"رصيد افتتاحي للزبون: {customer.Name}",
                "CustomerOpening", customer.Id, $"C-{nextNo:D4}", _session.CurrentUserId, _session.CurrentUsername,
                [
                    (JournalPostingHelper.AccountsReceivableCode, opening, 0m, customer.Name),
                    (JournalPostingHelper.CapitalCode, 0m, opening, "رصيد افتتاحي")
                ], cancellationToken: cancellationToken);
        }

        await db.SaveChangesAsync(cancellationToken);
        await tx.CommitAsync(cancellationToken);

        await _auditService.RecordAsync(AuditAction.Create, "Customer", $"تم إضافة الزبون: {customer.Name}",
            entityId: customer.Id.ToString(), storeIdOverride: request.StoreId, cancellationToken: cancellationToken);

        return ServiceResult<Customer>.Success(customer);
    }

    public async Task<ServiceResult<Customer>> UpdateAsync(PartyUpdateRequest request, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(request.Name))
            return ServiceResult<Customer>.Failure("يرجى إدخال اسم الزبون.");

        await using var db = await _dbFactory.CreateDbContextAsync(cancellationToken);
        var customer = await db.Customers.FirstOrDefaultAsync(x => x.StoreId == request.StoreId && x.Id == request.PartyId && !x.IsDeleted, cancellationToken);
        if (customer is null)
            return ServiceResult<Customer>.Failure("الزبون غير موجود.");

        customer.Name = request.Name.Trim();
        customer.Phone = request.Phone?.Trim();
        customer.Address = request.Address?.Trim();
        customer.CreditLimit = request.CreditLimit.HasValue ? MoneyRules.RoundAmount(request.CreditLimit.Value) : null;
        customer.Notes = request.Notes?.Trim();
        customer.IsActive = request.IsActive;

        await db.SaveChangesAsync(cancellationToken);
        return ServiceResult<Customer>.Success(customer);
    }

    /// <summary>
    /// Collects existing customer debt. STRICT ACCOUNTING RULE:
    /// Debt collection NEVER creates new sales and NEVER increases profit!
    /// Posts Dr Cash (1010) / Cr Accounts Receivable (1100).
    /// </summary>
    public async Task<ServiceResult<CashTransaction>> CollectDebtAsync(PartyPaymentRequest request, CancellationToken cancellationToken = default)
    {
        if (request.Amount <= 0m)
            return ServiceResult<CashTransaction>.Failure("مبلغ التحصيل يجب أن يكون أكبر من صفر.");

        var amount = MoneyRules.RoundAmount(request.Amount);
        await using var db = await _dbFactory.CreateDbContextAsync(cancellationToken);

        if (!string.IsNullOrWhiteSpace(request.IdempotencyKey))
        {
            var existing = await db.CashTransactions.AsNoTracking()
                .FirstOrDefaultAsync(x => x.StoreId == request.StoreId && x.IdempotencyKey == request.IdempotencyKey, cancellationToken);
            if (existing is not null) return ServiceResult<CashTransaction>.Success(existing);
        }

        await using var tx = await db.Database.BeginTransactionAsync(cancellationToken);

        var customer = await db.Customers.FirstOrDefaultAsync(x => x.StoreId == request.StoreId && x.Id == request.PartyId && !x.IsDeleted, cancellationToken);
        if (customer is null)
            return ServiceResult<CashTransaction>.Failure("الزبون غير موجود.");

        if (amount > customer.CurrentBalance)
            return ServiceResult<CashTransaction>.Failure($"المبلغ أكبر من دين الزبون الحالي ({MoneyRules.Format(customer.CurrentBalance)}).");

        var cashBox = await JournalPostingHelper.GetOrThrowCashBoxAsync(db, request.StoreId, request.CashBoxId, cancellationToken);
        var recNo = await SequenceGenerator.NextNumberInContextAsync(db, request.StoreId, DocumentType.CustomerReceipt, cancellationToken);
        var jrnNo = await SequenceGenerator.NextNumberInContextAsync(db, request.StoreId, DocumentType.JournalEntry, cancellationToken);

        customer.TotalPayments = MoneyRules.RoundAmount(customer.TotalPayments + amount);
        customer.CurrentBalance = MoneyRules.RoundAmount(customer.CurrentBalance - amount);
        cashBox.CurrentBalance = MoneyRules.RoundAmount(cashBox.CurrentBalance + amount);

        var desc = string.IsNullOrWhiteSpace(request.Notes) ? $"تحصيل دين من الزبون: {customer.Name}" : request.Notes.Trim();

        db.CustomerLedgerEntries.Add(new CustomerLedgerEntry
        {
            StoreId = request.StoreId,
            CustomerId = customer.Id,
            TransactionType = PartyTransactionType.Payment,
            TransactionDateUtc = DateTime.UtcNow,
            Debit = 0m,
            Credit = amount,
            BalanceAfter = customer.CurrentBalance,
            ReferenceType = "CustomerReceipt",
            ReferenceNumber = recNo,
            Description = desc,
            UserId = _session.CurrentUserId,
            Username = _session.CurrentUsername
        });

        var cashTx = new CashTransaction
        {
            StoreId = request.StoreId,
            TransactionNumber = recNo,
            CashBoxId = cashBox.Id,
            TransactionType = CashTransactionType.CustomerDebtCollection,
            Direction = CashDirection.In,
            Amount = amount,
            BalanceAfter = cashBox.CurrentBalance,
            TransactionDateUtc = DateTime.UtcNow,
            ReferenceType = "CustomerReceipt",
            ReferenceId = customer.Id,
            ReferenceNumber = recNo,
            Description = desc,
            IdempotencyKey = request.IdempotencyKey,
            UserId = _session.CurrentUserId,
            Username = _session.CurrentUsername
        };
        db.CashTransactions.Add(cashTx);

        await JournalPostingHelper.PostEntryAsync(
            db, request.StoreId, jrnNo, desc,
            "CustomerReceipt", customer.Id, recNo, _session.CurrentUserId, _session.CurrentUsername,
            [
                (JournalPostingHelper.CashCode, amount, 0m, desc),
                (JournalPostingHelper.AccountsReceivableCode, 0m, amount, customer.Name)
            ], cancellationToken: cancellationToken);

        await db.SaveChangesAsync(cancellationToken);
        await tx.CommitAsync(cancellationToken);

        await _auditService.RecordAsync(AuditAction.Create, "CustomerReceipt",
            $"{desc} — المبلغ: {MoneyRules.Format(amount)} | المتبقي: {MoneyRules.Format(customer.CurrentBalance)}",
            entityId: cashTx.Id.ToString(), storeIdOverride: request.StoreId, cancellationToken: cancellationToken);

        return ServiceResult<CashTransaction>.Success(cashTx);
    }

    public async Task<IReadOnlyList<PartyStatementItem>> GetStatementAsync(Guid storeId, Guid customerId, CancellationToken cancellationToken = default)
    {
        await using var db = await _dbFactory.CreateDbContextAsync(cancellationToken);
        var entries = await db.CustomerLedgerEntries
            .AsNoTracking()
            .Where(x => x.StoreId == storeId && x.CustomerId == customerId)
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
