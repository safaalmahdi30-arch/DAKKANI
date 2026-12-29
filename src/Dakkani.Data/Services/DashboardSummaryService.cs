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

        var storeUsers = await db.Users
            .AsNoTracking()
            .Where(x => x.StoreId == storeId && !x.IsDeleted)
            .OrderBy(x => x.Role)
            .ThenBy(x => x.FullName)
            .Select(x => new { x.Id, x.FullName, x.Username, x.Role, x.IsActive })
            .ToListAsync(cancellationToken);

        var storeAccounts = await db.Accounts
            .AsNoTracking()
            .Where(x => x.StoreId == storeId && !x.IsDeleted && x.IsActive)
            .OrderBy(x => x.Code)
            .Select(x => new { x.Code, x.Name, x.AccountType })
            .ToListAsync(cancellationToken);

        var usersCount = storeUsers.Count;
        var accountsCount = storeAccounts.Count;
        var auditCount = await db.AuditLogs.CountAsync(x => x.StoreId == storeId, cancellationToken);

        var recentActivities = await db.AuditLogs
            .AsNoTracking()
            .Where(x => x.StoreId == storeId)
            .OrderByDescending(x => x.TimestampUtc)
            .Take(8)
            .ToListAsync(cancellationToken);

        var userItems = storeUsers
            .Select(u => new DashboardUserItem(
                u.Id,
                u.FullName,
                u.Username,
                GetArabicRole(u.Role),
                u.IsActive,
                u.IsActive ? "نشط" : "معطّل"))
            .ToList();

        var accountItems = storeAccounts
            .Select(a => new DashboardAccountItem(
                a.Code,
                a.Name,
                GetArabicAccountType(a.AccountType)))
            .ToList();

        var activityItems = recentActivities
            .Select(a => new DashboardActivityItem(
                a.TimestampUtc,
                a.Username,
                GetArabicAuditAction(a.Action),
                a.Description))
            .ToList();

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
            RecentActivities: recentActivities,
            AccountsCount: accountsCount,
            Users: userItems,
            Accounts: accountItems,
            RecentActivityItems: activityItems);
    }

    public static string GetArabicRole(UserRole role) => role switch
    {
        UserRole.Admin => "مدير",
        UserRole.Cashier => "كاشير",
        UserRole.InventoryManager => "مسؤول مخزون",
        UserRole.Accountant => "محاسب",
        _ => role.ToString()
    };

    public static string GetArabicAccountType(LedgerAccountType type) => type switch
    {
        LedgerAccountType.Asset => "أصول",
        LedgerAccountType.Liability => "التزامات",
        LedgerAccountType.Equity => "حقوق ملكية",
        LedgerAccountType.Revenue => "إيرادات",
        LedgerAccountType.CostOfGoodsSold => "تكلفة مبيعات",
        LedgerAccountType.Expense => "مصروفات",
        _ => type.ToString()
    };

    public static string GetArabicAuditAction(AuditAction action) => action switch
    {
        AuditAction.Create => "إنشاء",
        AuditAction.Update => "تعديل",
        AuditAction.Delete => "حذف",
        AuditAction.Login => "تسجيل دخول",
        AuditAction.Logout => "تسجيل خروج",
        AuditAction.LoginFailed => "دخول فاشل",
        AuditAction.Lock => "قفل النظام",
        AuditAction.Unlock => "فك القفل",
        AuditAction.PasswordChange => "تغيير كلمة المرور",
        AuditAction.PostInvoice => "ترحيل فاتورة",
        AuditAction.VoidInvoice => "إلغاء فاتورة",
        AuditAction.ReturnInvoice => "مرتجع",
        AuditAction.PriceChange => "تعديل سعر",
        AuditAction.StockAdjustment => "حركة مخزون",
        AuditAction.Backup => "نسخة احتياطية",
        AuditAction.Restore => "استعادة نسخة",
        AuditAction.DailyClose => "إقفال يومي",
        AuditAction.SettingsChange => "تعديل إعدادات",
        AuditAction.PermissionChange => "تعديل صلاحيات",
        AuditAction.StoreCreate => "إنشاء محل",
        AuditAction.StoreSwitch => "تبديل محل",
        _ => action.ToString()
    };
}
