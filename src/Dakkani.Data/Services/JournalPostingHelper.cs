using Dakkani.Domain.Common;
using Dakkani.Domain.Entities;
using Dakkani.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace Dakkani.Data.Services;

/// <summary>
/// Internal double-entry ledger helper guaranteeing every posted journal entry balances (Debits == Credits).
/// </summary>
internal static class JournalPostingHelper
{
    public const string CashCode = "1010";
    public const string AccountsReceivableCode = "1100";
    public const string InventoryCode = "1200";
    public const string AccountsPayableCode = "2010";
    public const string CapitalCode = "3010";
    public const string SalesRevenueCode = "4010";
    public const string SalesReturnsCode = "4020";
    public const string CogsCode = "5010";
    public const string OperatingExpenseCode = "6010";

    public static async Task<CashBox> GetOrThrowCashBoxAsync(
        DakkaniDbContext db,
        Guid storeId,
        Guid? cashBoxId,
        CancellationToken cancellationToken)
    {
        var box = cashBoxId.HasValue
            ? await db.CashBoxes.FirstOrDefaultAsync(x => x.StoreId == storeId && x.Id == cashBoxId.Value && !x.IsDeleted, cancellationToken)
            : await db.CashBoxes.FirstOrDefaultAsync(x => x.StoreId == storeId && x.IsDefault && !x.IsDeleted, cancellationToken);

        return box ?? throw new InvalidOperationException("الصندوق غير موجود لهذا المحل.");
    }

    public static async Task<JournalEntry?> PostEntryAsync(
        DakkaniDbContext db,
        Guid storeId,
        string entryNumber,
        string description,
        string referenceType,
        Guid? referenceId,
        string? referenceNumber,
        Guid? userId,
        string username,
        IReadOnlyList<(string AccountCode, decimal Debit, decimal Credit, string? Memo)> rawLines,
        bool isReversal = false,
        Guid? reversedEntryId = null,
        CancellationToken cancellationToken = default)
    {
        var lines = rawLines
            .Where(l => l.Debit > 0m || l.Credit > 0m)
            .Select(l => (l.AccountCode, Debit: MoneyRules.RoundAmount(l.Debit), Credit: MoneyRules.RoundAmount(l.Credit), l.Memo))
            .Where(l => l.Debit > 0m || l.Credit > 0m)
            .ToList();

        if (lines.Count == 0) return null;

        var totalDebit = lines.Sum(l => l.Debit);
        var totalCredit = lines.Sum(l => l.Credit);
        if (totalDebit != totalCredit)
        {
            throw new InvalidOperationException($"القيد المحاسبي غير متوازن: المدين ({totalDebit:N2}) != الدائن ({totalCredit:N2})");
        }

        var accounts = await db.Accounts
            .Where(a => a.StoreId == storeId && !a.IsDeleted)
            .ToDictionaryAsync(a => a.Code, cancellationToken);

        var entry = new JournalEntry
        {
            StoreId = storeId,
            EntryNumber = entryNumber,
            EntryDateUtc = DateTime.UtcNow,
            Description = description,
            ReferenceType = referenceType,
            ReferenceId = referenceId,
            ReferenceNumber = referenceNumber,
            IsReversal = isReversal,
            ReversedEntryId = reversedEntryId,
            UserId = userId,
            Username = username
        };

        foreach (var l in lines)
        {
            if (!accounts.TryGetValue(l.AccountCode, out var account))
                throw new InvalidOperationException($"الحساب المحاسبي ({l.AccountCode}) غير موجود في دليل حسابات المحل.");

            entry.Lines.Add(new JournalEntryLine
            {
                StoreId = storeId,
                AccountId = account.Id,
                Debit = l.Debit,
                Credit = l.Credit,
                Memo = l.Memo
            });
        }

        db.JournalEntries.Add(entry);
        return entry;
    }

    public static string GetArabicPaymentMethod(PaymentMethod method) => method switch
    {
        PaymentMethod.Cash => "نقدي",
        PaymentMethod.Credit => "آجل",
        PaymentMethod.Partial => "دفع جزئي",
        _ => method.ToString()
    };

    public static string GetArabicInvoiceStatus(InvoiceStatus status) => status switch
    {
        InvoiceStatus.Draft => "مسودة",
        InvoiceStatus.Posted => "مرحّلة",
        InvoiceStatus.PartiallyReturned => "مرتجع جزئي",
        InvoiceStatus.Returned => "مرتجع بالكامل",
        InvoiceStatus.Voided => "ملغاة",
        _ => status.ToString()
    };

    public static string GetArabicCashType(CashTransactionType type) => type switch
    {
        CashTransactionType.OpeningBalance => "رصيد افتتاحي",
        CashTransactionType.CashSale => "مبيعات نقدية",
        CashTransactionType.CustomerDebtCollection => "تحصيل دين زبون",
        CashTransactionType.OtherReceipt => "مقبوضات أخرى",
        CashTransactionType.CashPurchase => "مشتريات نقدية",
        CashTransactionType.SupplierPayment => "سداد مورد",
        CashTransactionType.ExpensePayment => "سداد مصروف",
        CashTransactionType.SaleReturnRefund => "رد نقدي لمرتجع بيع",
        CashTransactionType.PurchaseReturnReceipt => "استرداد نقدي لمرتجع شراء",
        CashTransactionType.OtherPayment => "مدفوعات أخرى",
        CashTransactionType.CapitalDeposit => "إيداع رأس مال",
        CashTransactionType.CapitalWithdrawal => "مسحوبات رأس مال",
        CashTransactionType.DailyCloseVariance => "فرق إقفال يومي",
        _ => type.ToString()
    };

    public static string GetArabicPartyTxType(PartyTransactionType type) => type switch
    {
        PartyTransactionType.OpeningBalance => "رصيد افتتاحي",
        PartyTransactionType.Invoice => "فاتورة",
        PartyTransactionType.Payment => "دفعة / تحصيل",
        PartyTransactionType.Return => "مرتجع",
        PartyTransactionType.Adjustment => "تسوية",
        _ => type.ToString()
    };
}
