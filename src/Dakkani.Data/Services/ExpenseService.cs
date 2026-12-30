using Dakkani.Application.Abstractions;
using Dakkani.Application.Common;
using Dakkani.Domain.Common;
using Dakkani.Domain.Entities;
using Dakkani.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace Dakkani.Data.Services;

public sealed class ExpenseService : IExpenseService
{
    private readonly IDbContextFactory<DakkaniDbContext> _dbFactory;
    private readonly ISequenceGenerator _sequenceGenerator;
    private readonly IAuditService _auditService;
    private readonly ICurrentSession _session;

    public ExpenseService(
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

    public async Task<IReadOnlyList<ExpenseCategory>> GetCategoriesAsync(Guid storeId, CancellationToken cancellationToken = default)
    {
        await using var db = await _dbFactory.CreateDbContextAsync(cancellationToken);
        return await db.ExpenseCategories.AsNoTracking()
            .Where(x => x.StoreId == storeId && !x.IsDeleted && x.IsActive)
            .OrderBy(x => x.Name)
            .ToListAsync(cancellationToken);
    }

    public async Task<ServiceResult<ExpenseCategory>> CreateCategoryAsync(Guid storeId, string name, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(name))
            return ServiceResult<ExpenseCategory>.Failure("يرجى إدخال اسم تصنيف المصروف.");

        var trimmed = name.Trim();
        await using var db = await _dbFactory.CreateDbContextAsync(cancellationToken);
        if (await db.ExpenseCategories.AnyAsync(x => x.StoreId == storeId && !x.IsDeleted && x.Name.ToLower() == trimmed.ToLower(), cancellationToken))
            return ServiceResult<ExpenseCategory>.Failure("تصنيف المصروف موجود بالفعل.");

        var cat = new ExpenseCategory { StoreId = storeId, Name = trimmed, IsActive = true };
        db.ExpenseCategories.Add(cat);
        await db.SaveChangesAsync(cancellationToken);
        return ServiceResult<ExpenseCategory>.Success(cat);
    }

    public async Task<IReadOnlyList<ExpenseListItem>> GetExpensesAsync(Guid storeId, DateTime? fromUtc = null, DateTime? toUtc = null, CancellationToken cancellationToken = default)
    {
        await using var db = await _dbFactory.CreateDbContextAsync(cancellationToken);
        var q = db.Expenses.AsNoTracking().Include(x => x.Category)
            .Where(x => x.StoreId == storeId && !x.IsDeleted);
        if (fromUtc.HasValue) q = q.Where(x => x.ExpenseDateUtc >= fromUtc.Value);
        if (toUtc.HasValue) q = q.Where(x => x.ExpenseDateUtc <= toUtc.Value);

        var rows = await q.OrderByDescending(x => x.ExpenseDateUtc).ToListAsync(cancellationToken);
        return rows.Select(e => new ExpenseListItem(
            e.Id, e.ExpenseNumber, e.ExpenseDateUtc, e.Category?.Name ?? "-",
            e.Amount, JournalPostingHelper.GetArabicPaymentMethod(e.PaymentMethod),
            e.Description, e.Username)).ToList();
    }

    public async Task<ServiceResult<Expense>> CreateExpenseAsync(ExpenseCreateRequest request, CancellationToken cancellationToken = default)
    {
        if (request.Amount <= 0m)
            return ServiceResult<Expense>.Failure("مبلغ المصروف يجب أن يكون أكبر من صفر.");
        if (string.IsNullOrWhiteSpace(request.Description))
            return ServiceResult<Expense>.Failure("يرجى إدخال وصف المصروف.");

        var amount = MoneyRules.RoundAmount(request.Amount);
        await using var db = await _dbFactory.CreateDbContextAsync(cancellationToken);

        if (!string.IsNullOrWhiteSpace(request.IdempotencyKey))
        {
            var existing = await db.Expenses.AsNoTracking()
                .FirstOrDefaultAsync(x => x.StoreId == request.StoreId && x.IdempotencyKey == request.IdempotencyKey, cancellationToken);
            if (existing is not null) return ServiceResult<Expense>.Success(existing);
        }

        await using var tx = await db.Database.BeginTransactionAsync(cancellationToken);

        var category = await db.ExpenseCategories.FirstOrDefaultAsync(x => x.StoreId == request.StoreId && x.Id == request.ExpenseCategoryId && !x.IsDeleted, cancellationToken);
        if (category is null)
            return ServiceResult<Expense>.Failure("تصنيف المصروف غير صالح.");

        CashBox? cashBox = null;
        if (request.PaymentMethod == PaymentMethod.Cash)
        {
            cashBox = await JournalPostingHelper.GetOrThrowCashBoxAsync(db, request.StoreId, request.CashBoxId, cancellationToken);
            if (cashBox.CurrentBalance < amount)
                return ServiceResult<Expense>.Failure($"رصيد الصندوق غير كافٍ لسداد المصروف ({MoneyRules.Format(cashBox.CurrentBalance)}).");
        }

        var expNo = await SequenceGenerator.NextNumberInContextAsync(db, request.StoreId, DocumentType.Expense, cancellationToken);
        var jrnNo = await SequenceGenerator.NextNumberInContextAsync(db, request.StoreId, DocumentType.JournalEntry, cancellationToken);

        var expense = new Expense
        {
            StoreId = request.StoreId,
            ExpenseNumber = expNo,
            ExpenseCategoryId = category.Id,
            Amount = amount,
            ExpenseDateUtc = DateTime.UtcNow,
            PaymentMethod = request.PaymentMethod,
            CashBoxId = cashBox?.Id,
            Description = request.Description.Trim(),
            Notes = request.Notes?.Trim(),
            IdempotencyKey = request.IdempotencyKey,
            UserId = _session.CurrentUserId,
            Username = _session.CurrentUsername
        };
        db.Expenses.Add(expense);

        if (cashBox is not null)
        {
            cashBox.CurrentBalance = MoneyRules.RoundAmount(cashBox.CurrentBalance - amount);
            db.CashTransactions.Add(new CashTransaction
            {
                StoreId = request.StoreId,
                TransactionNumber = await SequenceGenerator.NextNumberInContextAsync(db, request.StoreId, DocumentType.CashTransaction, cancellationToken),
                CashBoxId = cashBox.Id,
                TransactionType = CashTransactionType.ExpensePayment,
                Direction = CashDirection.Out,
                Amount = amount,
                BalanceAfter = cashBox.CurrentBalance,
                TransactionDateUtc = DateTime.UtcNow,
                ReferenceType = "Expense",
                ReferenceId = expense.Id,
                ReferenceNumber = expNo,
                Description = $"مصروف ({category.Name}): {expense.Description}",
                UserId = _session.CurrentUserId,
                Username = _session.CurrentUsername
            });
        }

        await JournalPostingHelper.PostEntryAsync(
            db, request.StoreId, jrnNo, $"مصروف ({category.Name}): {expense.Description}",
            "Expense", expense.Id, expNo, _session.CurrentUserId, _session.CurrentUsername,
            [
                (JournalPostingHelper.OperatingExpenseCode, amount, 0m, category.Name),
                (request.PaymentMethod == PaymentMethod.Cash ? JournalPostingHelper.CashCode : JournalPostingHelper.AccountsPayableCode, 0m, amount, expense.Description)
            ], cancellationToken: cancellationToken);

        await db.SaveChangesAsync(cancellationToken);
        await tx.CommitAsync(cancellationToken);

        await _auditService.RecordAsync(AuditAction.Create, "Expense",
            $"تسجيل مصروف ({category.Name}): {MoneyRules.Format(amount)} — {expense.Description}",
            entityId: expense.Id.ToString(), storeIdOverride: request.StoreId, cancellationToken: cancellationToken);

        return ServiceResult<Expense>.Success(expense);
    }
}
