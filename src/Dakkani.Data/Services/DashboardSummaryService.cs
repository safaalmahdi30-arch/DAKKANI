using Dakkani.Application.Abstractions;
using Dakkani.Domain.Accounting;
using Dakkani.Domain.Common;
using Dakkani.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace Dakkani.Data.Services;

/// <summary>
/// Computes strictly REAL dashboard metrics from SQLite — zero placeholder/mock numbers.
/// </summary>
public sealed class DashboardSummaryService : IDashboardSummaryService
{
    private readonly IDbContextFactory<DakkaniDbContext> _dbFactory;

    public DashboardSummaryService(IDbContextFactory<DakkaniDbContext> dbFactory)
    {
        _dbFactory = dbFactory;
    }

    public async Task<DashboardSnapshot> GetSnapshotAsync(
        Guid storeId,
        DateTime? localDate = null,
        CancellationToken cancellationToken = default)
    {
        var dayStartLocal = (localDate ?? DateTime.Now).Date;
        var dayStartUtc = dayStartLocal.ToUniversalTime();
        var dayEndUtc = dayStartLocal.AddDays(1).ToUniversalTime();

        await using var db = await _dbFactory.CreateDbContextAsync(cancellationToken);

        // Fetch strictly store-scoped slices and aggregate exact decimals in memory (SQLite decimal safety).
        var todaySalesInvoices = await db.SaleInvoices
            .AsNoTracking()
            .Where(x => x.StoreId == storeId &&
                        !x.IsDeleted &&
                        x.Status != InvoiceStatus.Voided &&
                        x.InvoiceDateUtc >= dayStartUtc &&
                        x.InvoiceDateUtc < dayEndUtc)
            .Select(x => new { x.NetTotal, x.PaidAmount, x.RemainingAmount, x.TotalCostOfGoodsSold })
            .ToListAsync(cancellationToken);

        var todaySaleReturns = await db.SaleReturns
            .AsNoTracking()
            .Where(x => x.StoreId == storeId &&
                        !x.IsDeleted &&
                        x.ReturnDateUtc >= dayStartUtc &&
                        x.ReturnDateUtc < dayEndUtc)
            .Select(x => new { x.TotalReturnAmount, x.TotalCostReversed })
            .ToListAsync(cancellationToken);

        var todayExpenses = await db.Expenses
            .AsNoTracking()
            .Where(x => x.StoreId == storeId &&
                        !x.IsDeleted &&
                        x.ExpenseDateUtc >= dayStartUtc &&
                        x.ExpenseDateUtc < dayEndUtc)
            .Select(x => x.Amount)
            .ToListAsync(cancellationToken);

        var todayCashTx = await db.CashTransactions
            .AsNoTracking()
            .Where(x => x.StoreId == storeId &&
                        !x.IsDeleted &&
                        x.TransactionDateUtc >= dayStartUtc &&
                        x.TransactionDateUtc < dayEndUtc)
            .Select(x => new { x.Direction, x.Amount })
            .ToListAsync(cancellationToken);

        var cashboxBalances = await db.CashBoxes
            .AsNoTracking()
            .Where(x => x.StoreId == storeId && !x.IsDeleted && x.IsActive)
            .Select(x => x.CurrentBalance)
            .ToListAsync(cancellationToken);

        var customerBalances = (await db.Customers
            .AsNoTracking()
            .Where(x => x.StoreId == storeId && !x.IsDeleted)
            .Select(x => x.CurrentBalance)
            .ToListAsync(cancellationToken))
            .Where(b => b > 0m)
            .ToList();

        var supplierBalances = (await db.Suppliers
            .AsNoTracking()
            .Where(x => x.StoreId == storeId && !x.IsDeleted)
            .Select(x => x.CurrentBalance)
            .ToListAsync(cancellationToken))
            .Where(b => b > 0m)
            .ToList();

        var products = await db.Products
            .AsNoTracking()
            .Where(x => x.StoreId == storeId && !x.IsDeleted && x.IsActive)
            .Select(x => new { x.CurrentQuantity, x.AverageCost, x.MinimumStock })
            .ToListAsync(cancellationToken);

        var usersCount = await db.Users.CountAsync(x => x.StoreId == storeId && !x.IsDeleted, cancellationToken);
        var auditCount = await db.AuditLogs.CountAsync(x => x.StoreId == storeId, cancellationToken);

        var recentActivities = await db.AuditLogs
            .AsNoTracking()
            .Where(x => x.StoreId == storeId)
            .OrderByDescending(x => x.TimestampUtc)
            .Take(10)
            .ToListAsync(cancellationToken);

        var grossSales = todaySalesInvoices.Sum(x => x.NetTotal);
        var returnsTotal = todaySaleReturns.Sum(x => x.TotalReturnAmount);
        var netSales = MoneyRules.RoundAmount(grossSales - returnsTotal);

        var cogs = MoneyRules.RoundAmount(
            todaySalesInvoices.Sum(x => x.TotalCostOfGoodsSold) -
            todaySaleReturns.Sum(x => x.TotalCostReversed));

        var operatingExpenses = MoneyRules.RoundAmount(todayExpenses.Sum());
        var netProfit = MovingWeightedAverageCalculator.CalculateNetProfit(netSales, cogs, operatingExpenses);

        var cashSales = MoneyRules.RoundAmount(todaySalesInvoices.Sum(x => x.PaidAmount));
        var creditSales = MoneyRules.RoundAmount(todaySalesInvoices.Sum(x => x.RemainingAmount));
        var receipts = MoneyRules.RoundAmount(todayCashTx.Where(x => x.Direction == CashDirection.In).Sum(x => x.Amount));
        var payments = MoneyRules.RoundAmount(todayCashTx.Where(x => x.Direction == CashDirection.Out).Sum(x => x.Amount));
        var cashboxBalance = MoneyRules.RoundAmount(cashboxBalances.Sum());
        var customerDebts = MoneyRules.RoundAmount(customerBalances.Sum());
        var supplierPayables = MoneyRules.RoundAmount(supplierBalances.Sum());
        var inventoryValue = MoneyRules.RoundAmount(products.Sum(x => x.CurrentQuantity * x.AverageCost));
        var lowStockCount = products.Count(x => x.CurrentQuantity <= x.MinimumStock);

        return new DashboardSnapshot(
            TodaySales: netSales,
            TodayNetProfit: netProfit,
            TodayCashSales: cashSales,
            TodayCreditSales: creditSales,
            TodayReceipts: receipts,
            TodayPayments: payments,
            CashboxBalance: cashboxBalance,
            CustomerDebts: customerDebts,
            SupplierPayables: supplierPayables,
            InventoryValue: inventoryValue,
            ProductCount: products.Count,
            LowStockCount: lowStockCount,
            UsersCount: usersCount,
            AuditLogsCount: auditCount,
            RecentActivities: recentActivities);
    }
}
