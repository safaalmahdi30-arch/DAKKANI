using Dakkani.Application.Abstractions;
using Dakkani.Application.Common;
using Dakkani.Domain.Common;
using Dakkani.Domain.Entities;
using Dakkani.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace Dakkani.Data.Services;

public sealed class CashboxService : ICashboxService
{
    private readonly IDbContextFactory<DakkaniDbContext> _dbFactory;
    private readonly ISequenceGenerator _sequenceGenerator;
    private readonly IAuditService _auditService;
    private readonly ICurrentSession _session;

    public CashboxService(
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

    public async Task<CashboxSummary> GetSummaryAsync(Guid storeId, Guid? cashBoxId = null, CancellationToken cancellationToken = default)
    {
        await using var db = await _dbFactory.CreateDbContextAsync(cancellationToken);
        var box = await JournalPostingHelper.GetOrThrowCashBoxAsync(db, storeId, cashBoxId, cancellationToken);

        var txs = await db.CashTransactions
            .AsNoTracking()
            .Where(x => x.StoreId == storeId && x.CashBoxId == box.Id && !x.IsDeleted)
            .OrderByDescending(x => x.TransactionDateUtc)
            .ToListAsync(cancellationToken);

        var receipts = MoneyRules.RoundAmount(txs.Where(t => t.Direction == CashDirection.In).Sum(t => t.Amount));
        var payments = MoneyRules.RoundAmount(txs.Where(t => t.Direction == CashDirection.Out).Sum(t => t.Amount));

        var list = txs.Take(300).Select(t => new CashTransactionListItem(
            t.Id, t.TransactionNumber, t.TransactionDateUtc,
            JournalPostingHelper.GetArabicCashType(t.TransactionType),
            t.Direction == CashDirection.In ? "قبض (+)" : "صرف (-)",
            t.Amount, t.BalanceAfter, t.Description, t.ReferenceNumber, t.Username)).ToList();

        return new CashboxSummary(box.Id, box.Name, box.OpeningBalance, receipts, payments, box.CurrentBalance, list);
    }

    public async Task<ServiceResult<CashTransaction>> RecordManualEntryAsync(CashboxManualEntryRequest request, CancellationToken cancellationToken = default)
    {
        if (request.Amount <= 0m)
            return ServiceResult<CashTransaction>.Failure("المبلغ يجب أن يكون أكبر من صفر.");
        if (string.IsNullOrWhiteSpace(request.Description))
            return ServiceResult<CashTransaction>.Failure("يرجى كتابة بيان العملية.");

        var isInbound = request.TransactionType is CashTransactionType.OpeningBalance
            or CashTransactionType.CapitalDeposit or CashTransactionType.OtherReceipt;
        var isOutbound = request.TransactionType is CashTransactionType.CapitalWithdrawal
            or CashTransactionType.OtherPayment;

        if (!isInbound && !isOutbound)
            return ServiceResult<CashTransaction>.Failure("استخدم الشاشة المخصصة لهذا النوع من الحركات.");

        var amount = MoneyRules.RoundAmount(request.Amount);
        await using var db = await _dbFactory.CreateDbContextAsync(cancellationToken);
        await using var tx = await db.Database.BeginTransactionAsync(cancellationToken);

        var box = await JournalPostingHelper.GetOrThrowCashBoxAsync(db, request.StoreId, request.CashBoxId, cancellationToken);
        if (isOutbound && box.CurrentBalance < amount)
            return ServiceResult<CashTransaction>.Failure($"رصيد الصندوق غير كافٍ ({MoneyRules.Format(box.CurrentBalance)}).");

        var txNo = await SequenceGenerator.NextNumberInContextAsync(db, request.StoreId, DocumentType.CashTransaction, cancellationToken);
        var jrnNo = await SequenceGenerator.NextNumberInContextAsync(db, request.StoreId, DocumentType.JournalEntry, cancellationToken);

        box.CurrentBalance = MoneyRules.RoundAmount(isInbound ? box.CurrentBalance + amount : box.CurrentBalance - amount);
        if (request.TransactionType == CashTransactionType.OpeningBalance)
            box.OpeningBalance = MoneyRules.RoundAmount(box.OpeningBalance + amount);

        var cashTx = new CashTransaction
        {
            StoreId = request.StoreId,
            TransactionNumber = txNo,
            CashBoxId = box.Id,
            TransactionType = request.TransactionType,
            Direction = isInbound ? CashDirection.In : CashDirection.Out,
            Amount = amount,
            BalanceAfter = box.CurrentBalance,
            TransactionDateUtc = DateTime.UtcNow,
            ReferenceType = request.TransactionType.ToString(),
            ReferenceNumber = request.ReferenceNumber?.Trim() ?? txNo,
            Description = request.Description.Trim(),
            IdempotencyKey = request.IdempotencyKey,
            UserId = _session.CurrentUserId,
            Username = _session.CurrentUsername
        };
        db.CashTransactions.Add(cashTx);

        // Capital deposits & opening balances are posted to Equity (3010), NOT Revenue!
        if (isInbound)
        {
            await JournalPostingHelper.PostEntryAsync(
                db, request.StoreId, jrnNo, cashTx.Description, "CashTransaction", cashTx.Id, txNo,
                _session.CurrentUserId, _session.CurrentUsername,
                [
                    (JournalPostingHelper.CashCode, amount, 0m, cashTx.Description),
                    (JournalPostingHelper.CapitalCode, 0m, amount, JournalPostingHelper.GetArabicCashType(request.TransactionType))
                ], cancellationToken: cancellationToken);
        }
        else
        {
            var contraAccount = request.TransactionType == CashTransactionType.CapitalWithdrawal
                ? JournalPostingHelper.CapitalCode
                : JournalPostingHelper.OperatingExpenseCode;

            await JournalPostingHelper.PostEntryAsync(
                db, request.StoreId, jrnNo, cashTx.Description, "CashTransaction", cashTx.Id, txNo,
                _session.CurrentUserId, _session.CurrentUsername,
                [
                    (contraAccount, amount, 0m, cashTx.Description),
                    (JournalPostingHelper.CashCode, 0m, amount, cashTx.Description)
                ], cancellationToken: cancellationToken);
        }

        await db.SaveChangesAsync(cancellationToken);
        await tx.CommitAsync(cancellationToken);

        await _auditService.RecordAsync(AuditAction.Create, "CashTransaction",
            $"{JournalPostingHelper.GetArabicCashType(request.TransactionType)}: {MoneyRules.Format(amount)} — {cashTx.Description}",
            entityId: cashTx.Id.ToString(), storeIdOverride: request.StoreId, cancellationToken: cancellationToken);

        return ServiceResult<CashTransaction>.Success(cashTx);
    }

    public async Task<ServiceResult<DailyCashClose>> CloseDayAsync(DailyCloseRequest request, CancellationToken cancellationToken = default)
    {
        if (request.ActualCountedBalance < 0m)
            return ServiceResult<DailyCashClose>.Failure("الرصيد الفعلي المعدود لا يمكن أن يكون سالباً.");

        await using var db = await _dbFactory.CreateDbContextAsync(cancellationToken);
        await using var tx = await db.Database.BeginTransactionAsync(cancellationToken);

        var box = await JournalPostingHelper.GetOrThrowCashBoxAsync(db, request.StoreId, request.CashBoxId, cancellationToken);
        var todayStartUtc = DateTime.Now.Date.ToUniversalTime();
        var todayEndUtc = DateTime.Now.Date.AddDays(1).ToUniversalTime();

        var todayTxs = await db.CashTransactions
            .AsNoTracking()
            .Where(x => x.StoreId == request.StoreId && x.CashBoxId == box.Id && !x.IsDeleted &&
                        x.TransactionDateUtc >= todayStartUtc && x.TransactionDateUtc < todayEndUtc)
            .ToListAsync(cancellationToken);

        var receipts = MoneyRules.RoundAmount(todayTxs.Where(t => t.Direction == CashDirection.In).Sum(t => t.Amount));
        var payments = MoneyRules.RoundAmount(todayTxs.Where(t => t.Direction == CashDirection.Out).Sum(t => t.Amount));
        var expected = MoneyRules.RoundAmount(box.CurrentBalance);
        var actual = MoneyRules.RoundAmount(request.ActualCountedBalance);
        var variance = MoneyRules.RoundAmount(actual - expected);

        var close = new DailyCashClose
        {
            StoreId = request.StoreId,
            CashBoxId = box.Id,
            BusinessDateUtc = todayStartUtc,
            ClosedAtUtc = DateTime.UtcNow,
            ExpectedBalance = expected,
            ActualCountedBalance = actual,
            VarianceAmount = variance,
            TotalReceipts = receipts,
            TotalPayments = payments,
            Notes = request.Notes?.Trim(),
            ClosedByUserId = _session.CurrentUserId,
            ClosedByUsername = _session.CurrentUsername
        };
        db.DailyCashCloses.Add(close);

        if (variance != 0m)
        {
            var txNo = await SequenceGenerator.NextNumberInContextAsync(db, request.StoreId, DocumentType.CashTransaction, cancellationToken);
            var jrnNo = await SequenceGenerator.NextNumberInContextAsync(db, request.StoreId, DocumentType.JournalEntry, cancellationToken);
            box.CurrentBalance = actual;
            var absVar = Math.Abs(variance);
            var dir = variance > 0m ? CashDirection.In : CashDirection.Out;
            var desc = variance > 0m ? "فائض جرد صندوق (إقفال يومي)" : "عجز جرد صندوق (إقفال يومي)";

            db.CashTransactions.Add(new CashTransaction
            {
                StoreId = request.StoreId,
                TransactionNumber = txNo,
                CashBoxId = box.Id,
                TransactionType = CashTransactionType.DailyCloseVariance,
                Direction = dir,
                Amount = absVar,
                BalanceAfter = actual,
                TransactionDateUtc = DateTime.UtcNow,
                ReferenceType = "DailyCashClose",
                ReferenceId = close.Id,
                ReferenceNumber = txNo,
                Description = desc,
                UserId = _session.CurrentUserId,
                Username = _session.CurrentUsername
            });

            if (variance > 0m)
            {
                await JournalPostingHelper.PostEntryAsync(db, request.StoreId, jrnNo, desc, "DailyCashClose", close.Id, txNo,
                    _session.CurrentUserId, _session.CurrentUsername,
                    [(JournalPostingHelper.CashCode, absVar, 0m, desc), (JournalPostingHelper.CapitalCode, 0m, absVar, desc)],
                    cancellationToken: cancellationToken);
            }
            else
            {
                await JournalPostingHelper.PostEntryAsync(db, request.StoreId, jrnNo, desc, "DailyCashClose", close.Id, txNo,
                    _session.CurrentUserId, _session.CurrentUsername,
                    [(JournalPostingHelper.OperatingExpenseCode, absVar, 0m, desc), (JournalPostingHelper.CashCode, 0m, absVar, desc)],
                    cancellationToken: cancellationToken);
            }
        }

        await db.SaveChangesAsync(cancellationToken);
        await tx.CommitAsync(cancellationToken);

        await _auditService.RecordAsync(AuditAction.DailyClose, "DailyCashClose",
            $"إقفال يومي للصندوق — المتوقع: {MoneyRules.Format(expected)} | الفعلي: {MoneyRules.Format(actual)} | الفرق: {MoneyRules.Format(variance)}",
            entityId: close.Id.ToString(), storeIdOverride: request.StoreId, cancellationToken: cancellationToken);

        return ServiceResult<DailyCashClose>.Success(close);
    }

    public async Task<IReadOnlyList<DailyCashClose>> GetDailyClosesAsync(Guid storeId, CancellationToken cancellationToken = default)
    {
        await using var db = await _dbFactory.CreateDbContextAsync(cancellationToken);
        return await db.DailyCashCloses.AsNoTracking()
            .Where(x => x.StoreId == storeId && !x.IsDeleted)
            .OrderByDescending(x => x.ClosedAtUtc)
            .Take(100)
            .ToListAsync(cancellationToken);
    }
}
