using Dakkani.Application.Abstractions;
using Dakkani.Domain.Accounting;
using Dakkani.Domain.Common;
using Dakkani.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace Dakkani.Data.Services;

public sealed class AccountingService : IAccountingService
{
    private readonly IDbContextFactory<DakkaniDbContext> _dbFactory;

    public AccountingService(IDbContextFactory<DakkaniDbContext> dbFactory)
    {
        _dbFactory = dbFactory;
    }

    public async Task<ProfitAndLossSummary> GetProfitAndLossAsync(Guid storeId, DateTime fromUtc, DateTime toUtc, CancellationToken cancellationToken = default)
    {
        await using var db = await _dbFactory.CreateDbContextAsync(cancellationToken);

        var sales = await db.SaleInvoices.AsNoTracking()
            .Where(x => x.StoreId == storeId && !x.IsDeleted && x.Status != InvoiceStatus.Voided &&
                        x.InvoiceDateUtc >= fromUtc && x.InvoiceDateUtc <= toUtc)
            .Select(x => new { x.NetTotal, x.TotalCostOfGoodsSold })
            .ToListAsync(cancellationToken);

        var returns = await db.SaleReturns.AsNoTracking()
            .Where(x => x.StoreId == storeId && !x.IsDeleted &&
                        x.ReturnDateUtc >= fromUtc && x.ReturnDateUtc <= toUtc)
            .Select(x => new { x.TotalReturnAmount, x.TotalCostReversed })
            .ToListAsync(cancellationToken);

        var expenses = await db.Expenses.AsNoTracking()
            .Where(x => x.StoreId == storeId && !x.IsDeleted &&
                        x.ExpenseDateUtc >= fromUtc && x.ExpenseDateUtc <= toUtc)
            .Select(x => x.Amount)
            .ToListAsync(cancellationToken);

        var cashBalances = await db.CashBoxes.AsNoTracking()
            .Where(x => x.StoreId == storeId && !x.IsDeleted)
            .Select(x => x.CurrentBalance)
            .ToListAsync(cancellationToken);

        var products = await db.Products.AsNoTracking()
            .Where(x => x.StoreId == storeId && !x.IsDeleted && x.IsActive)
            .Select(x => new { x.CurrentQuantity, x.AverageCost })
            .ToListAsync(cancellationToken);

        var custDebts = (await db.Customers.AsNoTracking()
            .Where(x => x.StoreId == storeId && !x.IsDeleted)
            .Select(x => x.CurrentBalance)
            .ToListAsync(cancellationToken)).Where(b => b > 0m).Sum();

        var suppPayables = (await db.Suppliers.AsNoTracking()
            .Where(x => x.StoreId == storeId && !x.IsDeleted)
            .Select(x => x.CurrentBalance)
            .ToListAsync(cancellationToken)).Where(b => b > 0m).Sum();

        var grossSales = MoneyRules.RoundAmount(sales.Sum(x => x.NetTotal));
        var salesReturns = MoneyRules.RoundAmount(returns.Sum(x => x.TotalReturnAmount));
        var netSales = MoneyRules.RoundAmount(grossSales - salesReturns);
        var cogs = MoneyRules.RoundAmount(sales.Sum(x => x.TotalCostOfGoodsSold) - returns.Sum(x => x.TotalCostReversed));
        var grossProfit = MoneyRules.RoundAmount(netSales - cogs);
        var operatingExpenses = MoneyRules.RoundAmount(expenses.Sum());
        var netProfit = MovingWeightedAverageCalculator.CalculateNetProfit(netSales, cogs, operatingExpenses);
        var invValue = MoneyRules.RoundAmount(products.Sum(p => p.CurrentQuantity * p.AverageCost));

        return new ProfitAndLossSummary(
            fromUtc, toUtc, grossSales, salesReturns, netSales, cogs, grossProfit, operatingExpenses,
            netProfit, MoneyRules.RoundAmount(cashBalances.Sum()), invValue,
            MoneyRules.RoundAmount(custDebts), MoneyRules.RoundAmount(suppPayables));
    }

    public async Task<IReadOnlyList<AccountBalanceItem>> GetTrialBalanceAsync(Guid storeId, CancellationToken cancellationToken = default)
    {
        await using var db = await _dbFactory.CreateDbContextAsync(cancellationToken);
        var accounts = await db.Accounts.AsNoTracking()
            .Where(x => x.StoreId == storeId && !x.IsDeleted)
            .OrderBy(x => x.Code)
            .ToListAsync(cancellationToken);

        var lines = await db.JournalEntryLines.AsNoTracking()
            .Where(x => x.StoreId == storeId && !x.IsDeleted)
            .Select(x => new { x.AccountId, x.Debit, x.Credit })
            .ToListAsync(cancellationToken);

        return accounts.Select(a =>
        {
            var acctLines = lines.Where(l => l.AccountId == a.Id);
            var debit = MoneyRules.RoundAmount(acctLines.Sum(l => l.Debit));
            var credit = MoneyRules.RoundAmount(acctLines.Sum(l => l.Credit));
            var net = a.AccountType is LedgerAccountType.Asset or LedgerAccountType.CostOfGoodsSold or LedgerAccountType.Expense
                ? MoneyRules.RoundAmount(debit - credit)
                : MoneyRules.RoundAmount(credit - debit);

            return new AccountBalanceItem(
                a.Id, a.Code, a.Name, a.AccountType,
                DashboardSummaryService.GetArabicAccountType(a.AccountType),
                debit, credit, net);
        }).ToList();
    }

    public async Task<IReadOnlyList<JournalEntryListItem>> GetJournalEntriesAsync(Guid storeId, int maxCount = 200, CancellationToken cancellationToken = default)
    {
        await using var db = await _dbFactory.CreateDbContextAsync(cancellationToken);
        var entries = await db.JournalEntries.AsNoTracking()
            .Include(x => x.Lines)
            .Where(x => x.StoreId == storeId && !x.IsDeleted)
            .OrderByDescending(x => x.EntryDateUtc)
            .Take(Math.Clamp(maxCount, 1, 1000))
            .ToListAsync(cancellationToken);

        return entries.Select(e => new JournalEntryListItem(
            e.Id, e.EntryNumber, e.EntryDateUtc, e.Description, e.ReferenceNumber,
            e.IsReversal,
            MoneyRules.RoundAmount(e.Lines.Sum(l => l.Debit)),
            MoneyRules.RoundAmount(e.Lines.Sum(l => l.Credit)),
            e.Username)).ToList();
    }
}
