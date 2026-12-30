using System.Net;
using System.Text;
using Dakkani.Application.Abstractions;
using Dakkani.Application.Common;
using Dakkani.Domain.Common;
using Dakkani.Domain.Entities;
using Dakkani.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace Dakkani.Data.Services;

/// <summary>
/// Generates all 15 required DAKKANI reports directly from SQLite with UTF-8 BOM CSV
/// and printable Arabic RTL HTML/PDF export.
/// </summary>
public sealed class ReportingService : IReportingService
{
    private readonly IDbContextFactory<DakkaniDbContext> _dbFactory;
    private readonly IAccountingService _accountingService;

    public ReportingService(IDbContextFactory<DakkaniDbContext> dbFactory, IAccountingService accountingService)
    {
        _dbFactory = dbFactory;
        _accountingService = accountingService;
    }

    public async Task<ReportTableResult> GenerateReportAsync(
        Guid storeId,
        ReportKind kind,
        DateTime fromUtc,
        DateTime toUtc,
        CancellationToken cancellationToken = default)
    {
        await using var db = await _dbFactory.CreateDbContextAsync(cancellationToken);

        return kind switch
        {
            ReportKind.DailySales or ReportKind.WeeklySales or ReportKind.MonthlySales or ReportKind.YearlySales
                => await BuildSalesReportAsync(db, storeId, kind, fromUtc, toUtc, cancellationToken),
            ReportKind.ProfitAndLoss => await BuildProfitAndLossReportAsync(storeId, fromUtc, toUtc, cancellationToken),
            ReportKind.CashVsCreditSales => await BuildCashVsCreditReportAsync(db, storeId, fromUtc, toUtc, cancellationToken),
            ReportKind.Purchases => await BuildPurchasesReportAsync(db, storeId, fromUtc, toUtc, cancellationToken),
            ReportKind.Expenses => await BuildExpensesReportAsync(db, storeId, fromUtc, toUtc, cancellationToken),
            ReportKind.CashboxMovements => await BuildCashboxReportAsync(db, storeId, fromUtc, toUtc, cancellationToken),
            ReportKind.InventoryAndCount => await BuildInventoryReportAsync(db, storeId, cancellationToken),
            ReportKind.CustomerDebts => await BuildCustomerDebtsReportAsync(db, storeId, cancellationToken),
            ReportKind.SupplierPayables => await BuildSupplierPayablesReportAsync(db, storeId, cancellationToken),
            ReportKind.TopSellingProducts => await BuildTopSellingReportAsync(db, storeId, fromUtc, toUtc, cancellationToken),
            ReportKind.StagnantProducts => await BuildStagnantProductsReportAsync(db, storeId, fromUtc, toUtc, cancellationToken),
            ReportKind.Returns => await BuildReturnsReportAsync(db, storeId, fromUtc, toUtc, cancellationToken),
            _ => new ReportTableResult("تقرير", "لا توجد بيانات", [], [])
        };
    }

    public async Task<ServiceResult<string>> ExportReportToCsvAsync(ReportTableResult report, string filePath, CancellationToken cancellationToken = default)
    {
        try
        {
            var sb = new StringBuilder();
            sb.AppendLine(string.Join(",", report.Columns.Select(CsvEscape)));
            foreach (var row in report.Rows)
            {
                sb.AppendLine(string.Join(",", row.Select(CsvEscape)));
            }
            var dir = Path.GetDirectoryName(filePath);
            if (!string.IsNullOrWhiteSpace(dir)) Directory.CreateDirectory(dir);
            await File.WriteAllTextAsync(filePath, sb.ToString(), new UTF8Encoding(true), cancellationToken);
            return ServiceResult<string>.Success(filePath);
        }
        catch (Exception ex)
        {
            return ServiceResult<string>.Failure($"فشل تصدير CSV: {ex.Message}");
        }
    }

    public async Task<ServiceResult<string>> ExportReportToHtmlAsync(ReportTableResult report, Store store, string filePath, CancellationToken cancellationToken = default)
    {
        try
        {
            var sb = new StringBuilder();
            sb.AppendLine("<!DOCTYPE html><html lang=\"ar\" dir=\"rtl\"><head><meta charset=\"utf-8\"/>");
            sb.AppendLine($"<title>{WebUtility.HtmlEncode(report.Title)} — {WebUtility.HtmlEncode(store.Name)}</title>");
            sb.AppendLine("<style>body{font-family:Tajawal,Segoe UI,Arial,sans-serif;padding:24px;color:#0F172A;background:#fff}h1{color:#1D4ED8;margin:0 0 6px}p.sub{color:#475569;margin:0 0 18px}table{width:100%;border-collapse:collapse;margin-top:12px}th,td{border:1px solid #CBD5E1;padding:8px 10px;text-align:right;font-size:13px}th{background:#EFF6FF;color:#1E3A8A}tr:nth-child(even){background:#F8FAFC}@media print{.noprint{display:none}}</style></head><body>");
            sb.AppendLine($"<h1>{WebUtility.HtmlEncode(store.Name)} — {WebUtility.HtmlEncode(report.Title)}</h1>");
            sb.AppendLine($"<p class=\"sub\">{WebUtility.HtmlEncode(report.SummaryLine)} | تاريخ التقرير: {DateTime.Now:yyyy-MM-dd HH:mm}</p>");
            sb.AppendLine("<button class=\"noprint\" onclick=\"window.print()\">طباعة / حفظ كـ PDF</button>");
            sb.AppendLine("<table><thead><tr>");
            foreach (var col in report.Columns) sb.AppendLine($"<th>{WebUtility.HtmlEncode(col)}</th>");
            sb.AppendLine("</tr></thead><tbody>");
            foreach (var row in report.Rows)
            {
                sb.Append("<tr>");
                foreach (var cell in row) sb.Append($"<td>{WebUtility.HtmlEncode(cell)}</td>");
                sb.AppendLine("</tr>");
            }
            sb.AppendLine("</tbody></table></body></html>");
            var dir = Path.GetDirectoryName(filePath);
            if (!string.IsNullOrWhiteSpace(dir)) Directory.CreateDirectory(dir);
            await File.WriteAllTextAsync(filePath, sb.ToString(), new UTF8Encoding(true), cancellationToken);
            return ServiceResult<string>.Success(filePath);
        }
        catch (Exception ex)
        {
            return ServiceResult<string>.Failure($"فشل تصدير HTML/PDF: {ex.Message}");
        }
    }

    private static async Task<ReportTableResult> BuildSalesReportAsync(DakkaniDbContext db, Guid storeId, ReportKind kind, DateTime fromUtc, DateTime toUtc, CancellationToken ct)
    {
        var title = kind switch
        {
            ReportKind.DailySales => "تقرير المبيعات اليومية",
            ReportKind.WeeklySales => "تقرير المبيعات الأسبوعية",
            ReportKind.MonthlySales => "تقرير المبيعات الشهرية",
            _ => "تقرير المبيعات السنوية"
        };
        var invoices = await db.SaleInvoices.AsNoTracking()
            .Where(x => x.StoreId == storeId && !x.IsDeleted && x.Status != InvoiceStatus.Voided &&
                        x.InvoiceDateUtc >= fromUtc && x.InvoiceDateUtc <= toUtc)
            .OrderByDescending(x => x.InvoiceDateUtc)
            .ToListAsync(ct);

        var rows = invoices.Select(i => (IReadOnlyList<string>)[
            i.InvoiceNumber,
            i.InvoiceDateUtc.ToString("yyyy-MM-dd HH:mm"),
            i.CustomerNameSnapshot,
            JournalPostingHelper.GetArabicPaymentMethod(i.PaymentMethod),
            i.NetTotal.ToString("N2"),
            i.PaidAmount.ToString("N2"),
            i.RemainingAmount.ToString("N2"),
            i.TotalCostOfGoodsSold.ToString("N2")
        ]).ToList();

        return new ReportTableResult(
            title,
            $"عدد الفواتير: {invoices.Count} | إجمالي المبيعات: {MoneyRules.Format(invoices.Sum(i => i.NetTotal))}",
            ["رقم الفاتورة", "التاريخ", "الزبون", "الدفع", "الإجمالي", "المدفوع", "المتبقي", "التكلفة"],
            rows);
    }

    private async Task<ReportTableResult> BuildProfitAndLossReportAsync(Guid storeId, DateTime fromUtc, DateTime toUtc, CancellationToken ct)
    {
        var p = await _accountingService.GetProfitAndLossAsync(storeId, fromUtc, toUtc, ct);
        return new ReportTableResult(
            "تقرير الأرباح والخسائر",
            $"صافي الربح: {MoneyRules.Format(p.NetProfit)} | رصيد الصندوق (منفصل): {MoneyRules.Format(p.CashboxBalance)}",
            ["البند", "المبلغ (ر.ي)"],
            [
                ["إجمالي المبيعات", p.GrossSales.ToString("N2")],
                ["مرتجعات المبيعات", (-p.SalesReturns).ToString("N2")],
                ["صافي المبيعات", p.NetSales.ToString("N2")],
                ["تكلفة البضاعة المباعة (COGS)", p.CostOfGoodsSold.ToString("N2")],
                ["مجمل الربح", p.GrossProfit.ToString("N2")],
                ["المصروفات التشغيلية", p.OperatingExpenses.ToString("N2")],
                ["صافي الربح", p.NetProfit.ToString("N2")],
                ["رصيد الصندوق الحالي", p.CashboxBalance.ToString("N2")],
                ["قيمة المخزون الحالية", p.InventoryValue.ToString("N2")],
                ["ديون الزبائن", p.TotalCustomerDebts.ToString("N2")],
                ["مستحقات الموردين", p.TotalSupplierPayables.ToString("N2")]
            ]);
    }

    private static async Task<ReportTableResult> BuildCashVsCreditReportAsync(DakkaniDbContext db, Guid storeId, DateTime fromUtc, DateTime toUtc, CancellationToken ct)
    {
        var invoices = await db.SaleInvoices.AsNoTracking()
            .Where(x => x.StoreId == storeId && !x.IsDeleted && x.Status != InvoiceStatus.Voided &&
                        x.InvoiceDateUtc >= fromUtc && x.InvoiceDateUtc <= toUtc)
            .ToListAsync(ct);

        var rows = invoices.GroupBy(i => i.PaymentMethod).Select(g => (IReadOnlyList<string>)[
            JournalPostingHelper.GetArabicPaymentMethod(g.Key),
            g.Count().ToString(),
            g.Sum(x => x.NetTotal).ToString("N2"),
            g.Sum(x => x.PaidAmount).ToString("N2"),
            g.Sum(x => x.RemainingAmount).ToString("N2")
        ]).ToList();

        return new ReportTableResult(
            "تقرير المبيعات النقدية والآجلة",
            $"المدفوع: {MoneyRules.Format(invoices.Sum(i => i.PaidAmount))} | الآجل: {MoneyRules.Format(invoices.Sum(i => i.RemainingAmount))}",
            ["طريقة الدفع", "عدد الفواتير", "الإجمالي", "المدفوع", "المتبقي آجل"],
            rows);
    }

    private static async Task<ReportTableResult> BuildPurchasesReportAsync(DakkaniDbContext db, Guid storeId, DateTime fromUtc, DateTime toUtc, CancellationToken ct)
    {
        var list = await db.PurchaseInvoices.AsNoTracking()
            .Where(x => x.StoreId == storeId && !x.IsDeleted && x.Status != InvoiceStatus.Voided &&
                        x.InvoiceDateUtc >= fromUtc && x.InvoiceDateUtc <= toUtc)
            .OrderByDescending(x => x.InvoiceDateUtc)
            .ToListAsync(ct);

        return new ReportTableResult(
            "تقرير المشتريات",
            $"عدد الفواتير: {list.Count} | إجمالي المشتريات: {MoneyRules.Format(list.Sum(x => x.NetTotal))}",
            ["رقم الفاتورة", "التاريخ", "المورد", "الدفع", "الإجمالي", "المدفوع", "المتبقي"],
            list.Select(x => (IReadOnlyList<string>)[
                x.InvoiceNumber, x.InvoiceDateUtc.ToString("yyyy-MM-dd HH:mm"), x.SupplierNameSnapshot,
                JournalPostingHelper.GetArabicPaymentMethod(x.PaymentMethod),
                x.NetTotal.ToString("N2"), x.PaidAmount.ToString("N2"), x.RemainingAmount.ToString("N2")
            ]).ToList());
    }

    private static async Task<ReportTableResult> BuildExpensesReportAsync(DakkaniDbContext db, Guid storeId, DateTime fromUtc, DateTime toUtc, CancellationToken ct)
    {
        var list = await db.Expenses.AsNoTracking().Include(x => x.Category)
            .Where(x => x.StoreId == storeId && !x.IsDeleted && x.ExpenseDateUtc >= fromUtc && x.ExpenseDateUtc <= toUtc)
            .OrderByDescending(x => x.ExpenseDateUtc)
            .ToListAsync(ct);

        return new ReportTableResult(
            "تقرير المصروفات",
            $"إجمالي المصروفات: {MoneyRules.Format(list.Sum(x => x.Amount))}",
            ["رقم العملية", "التاريخ", "التصنيف", "الوصف", "الدفع", "المبلغ"],
            list.Select(x => (IReadOnlyList<string>)[
                x.ExpenseNumber, x.ExpenseDateUtc.ToString("yyyy-MM-dd HH:mm"), x.Category?.Name ?? "-",
                x.Description, JournalPostingHelper.GetArabicPaymentMethod(x.PaymentMethod), x.Amount.ToString("N2")
            ]).ToList());
    }

    private static async Task<ReportTableResult> BuildCashboxReportAsync(DakkaniDbContext db, Guid storeId, DateTime fromUtc, DateTime toUtc, CancellationToken ct)
    {
        var list = await db.CashTransactions.AsNoTracking()
            .Where(x => x.StoreId == storeId && !x.IsDeleted && x.TransactionDateUtc >= fromUtc && x.TransactionDateUtc <= toUtc)
            .OrderByDescending(x => x.TransactionDateUtc)
            .ToListAsync(ct);

        var receipts = list.Where(x => x.Direction == CashDirection.In).Sum(x => x.Amount);
        var payments = list.Where(x => x.Direction == CashDirection.Out).Sum(x => x.Amount);

        return new ReportTableResult(
            "تقرير حركة الصندوق",
            $"المقبوضات: {MoneyRules.Format(receipts)} | المدفوعات: {MoneyRules.Format(payments)}",
            ["الرقم", "التاريخ", "النوع", "الاتجاه", "المبلغ", "الرصيد بعد", "البيان"],
            list.Select(x => (IReadOnlyList<string>)[
                x.TransactionNumber, x.TransactionDateUtc.ToString("yyyy-MM-dd HH:mm"),
                JournalPostingHelper.GetArabicCashType(x.TransactionType),
                x.Direction == CashDirection.In ? "قبض" : "صرف",
                x.Amount.ToString("N2"), x.BalanceAfter.ToString("N2"), x.Description
            ]).ToList());
    }

    private static async Task<ReportTableResult> BuildInventoryReportAsync(DakkaniDbContext db, Guid storeId, CancellationToken ct)
    {
        var list = await db.Products.AsNoTracking().Include(x => x.Category).Include(x => x.BaseUnit)
            .Where(x => x.StoreId == storeId && !x.IsDeleted && x.IsActive)
            .OrderBy(x => x.Name)
            .ToListAsync(ct);

        var totalVal = list.Sum(x => x.CurrentQuantity * x.AverageCost);
        return new ReportTableResult(
            "تقرير المخزون والجرد",
            $"عدد الأصناف: {list.Count} | القيمة الإجمالية: {MoneyRules.Format(totalVal)}",
            ["الكود", "الصنف", "التصنيف", "الوحدة", "الكمية", "متوسط التكلفة", "القيمة", "الحالة"],
            list.Select(x => (IReadOnlyList<string>)[
                x.Code, x.Name, x.Category?.Name ?? "-", x.BaseUnit?.Name ?? "-",
                x.CurrentQuantity.ToString("0.####"), x.AverageCost.ToString("N2"),
                MoneyRules.RoundAmount(x.CurrentQuantity * x.AverageCost).ToString("N2"),
                x.CurrentQuantity <= 0m ? "نفد" : x.CurrentQuantity <= x.MinimumStock ? "منخفض" : "متوفر"
            ]).ToList());
    }

    private static async Task<ReportTableResult> BuildCustomerDebtsReportAsync(DakkaniDbContext db, Guid storeId, CancellationToken ct)
    {
        var list = (await db.Customers.AsNoTracking()
            .Where(x => x.StoreId == storeId && !x.IsDeleted)
            .OrderBy(x => x.Name)
            .ToListAsync(ct))
            .Where(x => x.CurrentBalance > 0m)
            .ToList();

        return new ReportTableResult(
            "تقرير ديون الزبائن",
            $"عدد المدينين: {list.Count} | إجمالي الديون: {MoneyRules.Format(list.Sum(x => x.CurrentBalance))}",
            ["الرقم", "اسم الزبون", "الهاتف", "إجمالي المشتريات", "إجمالي الدفعات", "الرصيد المتبقي"],
            list.Select(x => (IReadOnlyList<string>)[
                x.CustomerNumber.ToString(), x.Name, x.Phone ?? "-",
                x.TotalPurchases.ToString("N2"), x.TotalPayments.ToString("N2"), x.CurrentBalance.ToString("N2")
            ]).ToList());
    }

    private static async Task<ReportTableResult> BuildSupplierPayablesReportAsync(DakkaniDbContext db, Guid storeId, CancellationToken ct)
    {
        var list = (await db.Suppliers.AsNoTracking()
            .Where(x => x.StoreId == storeId && !x.IsDeleted)
            .OrderBy(x => x.Name)
            .ToListAsync(ct))
            .Where(x => x.CurrentBalance > 0m)
            .ToList();

        return new ReportTableResult(
            "تقرير مستحقات الموردين",
            $"عدد الموردين: {list.Count} | إجمالي المستحقات: {MoneyRules.Format(list.Sum(x => x.CurrentBalance))}",
            ["الرقم", "اسم المورد", "الهاتف", "إجمالي المشتريات", "إجمالي المدفوعات", "المستحق"],
            list.Select(x => (IReadOnlyList<string>)[
                x.SupplierNumber.ToString(), x.Name, x.Phone ?? "-",
                x.TotalPurchases.ToString("N2"), x.TotalPayments.ToString("N2"), x.CurrentBalance.ToString("N2")
            ]).ToList());
    }

    private static async Task<ReportTableResult> BuildTopSellingReportAsync(DakkaniDbContext db, Guid storeId, DateTime fromUtc, DateTime toUtc, CancellationToken ct)
    {
        var items = await db.SaleInvoiceItems.AsNoTracking()
            .Include(i => i.SaleInvoice)
            .Where(i => i.StoreId == storeId && !i.IsDeleted &&
                        i.SaleInvoice != null && i.SaleInvoice.Status != InvoiceStatus.Voided &&
                        i.SaleInvoice.InvoiceDateUtc >= fromUtc && i.SaleInvoice.InvoiceDateUtc <= toUtc)
            .ToListAsync(ct);

        var grouped = items
            .GroupBy(i => new { i.ProductId, i.ProductNameSnapshot })
            .Select(g => new
            {
                Name = g.Key.ProductNameSnapshot,
                Qty = g.Sum(x => x.BaseQuantity - x.ReturnedBaseQuantity),
                Revenue = g.Sum(x => x.LineTotal)
            })
            .OrderByDescending(x => x.Qty)
            .Take(50)
            .ToList();

        return new ReportTableResult(
            "تقرير الأصناف الأكثر مبيعاً",
            $"عدد الأصناف المباعة: {grouped.Count}",
            ["الصنف", "الكمية المباعة الصافية", "إجمالي المبيعات (ر.ي)"],
            grouped.Select(x => (IReadOnlyList<string>)[x.Name, x.Qty.ToString("0.####"), x.Revenue.ToString("N2")]).ToList());
    }

    private static async Task<ReportTableResult> BuildStagnantProductsReportAsync(DakkaniDbContext db, Guid storeId, DateTime fromUtc, DateTime toUtc, CancellationToken ct)
    {
        var soldIds = (await db.SaleInvoiceItems.AsNoTracking()
            .Include(i => i.SaleInvoice)
            .Where(i => i.StoreId == storeId && !i.IsDeleted &&
                        i.SaleInvoice != null && i.SaleInvoice.Status != InvoiceStatus.Voided &&
                        i.SaleInvoice.InvoiceDateUtc >= fromUtc && i.SaleInvoice.InvoiceDateUtc <= toUtc)
            .Select(i => i.ProductId)
            .Distinct()
            .ToListAsync(ct)).ToHashSet();

        var stagnant = (await db.Products.AsNoTracking()
            .Where(p => p.StoreId == storeId && !p.IsDeleted && p.IsActive)
            .ToListAsync(ct))
            .Where(p => !soldIds.Contains(p.Id) && p.CurrentQuantity > 0m)
            .OrderByDescending(p => p.CurrentQuantity * p.AverageCost)
            .ToList();

        return new ReportTableResult(
            "تقرير الأصناف الراكدة",
            $"أصناف لم تُبَع خلال الفترة: {stagnant.Count}",
            ["الكود", "الصنف", "الكمية المتوفرة", "متوسط التكلفة", "القيمة المجمدة"],
            stagnant.Select(p => (IReadOnlyList<string>)[
                p.Code, p.Name, p.CurrentQuantity.ToString("0.####"),
                p.AverageCost.ToString("N2"), MoneyRules.RoundAmount(p.CurrentQuantity * p.AverageCost).ToString("N2")
            ]).ToList());
    }

    private static async Task<ReportTableResult> BuildReturnsReportAsync(DakkaniDbContext db, Guid storeId, DateTime fromUtc, DateTime toUtc, CancellationToken ct)
    {
        var saleRets = await db.SaleReturns.AsNoTracking()
            .Where(r => r.StoreId == storeId && !r.IsDeleted && r.ReturnDateUtc >= fromUtc && r.ReturnDateUtc <= toUtc)
            .ToListAsync(ct);
        var purRets = await db.PurchaseReturns.AsNoTracking()
            .Where(r => r.StoreId == storeId && !r.IsDeleted && r.ReturnDateUtc >= fromUtc && r.ReturnDateUtc <= toUtc)
            .ToListAsync(ct);

        var rows = new List<IReadOnlyList<string>>();
        rows.AddRange(saleRets.Select(r => (IReadOnlyList<string>)["مرتجع بيع", r.ReturnNumber, r.ReturnDateUtc.ToString("yyyy-MM-dd HH:mm"), r.TotalReturnAmount.ToString("N2"), r.Reason ?? "-"]));
        rows.AddRange(purRets.Select(r => (IReadOnlyList<string>)["مرتجع شراء", r.ReturnNumber, r.ReturnDateUtc.ToString("yyyy-MM-dd HH:mm"), r.TotalReturnAmount.ToString("N2"), r.Reason ?? "-"]));

        return new ReportTableResult(
            "تقرير المرتجعات",
            $"مرتجعات البيع: {MoneyRules.Format(saleRets.Sum(x => x.TotalReturnAmount))} | مرتجعات الشراء: {MoneyRules.Format(purRets.Sum(x => x.TotalReturnAmount))}",
            ["النوع", "الرقم", "التاريخ", "المبلغ", "السبب"],
            rows);
    }

    private static string CsvEscape(string? value)
    {
        if (string.IsNullOrEmpty(value)) return "";
        if (value.Contains(',') || value.Contains('"') || value.Contains('\n'))
            return $"\"{value.Replace("\"", "\"\"")}\"";
        return value;
    }
}
