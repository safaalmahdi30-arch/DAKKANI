using Dakkani.Application.Abstractions;
using Dakkani.Domain.Common;
using Dakkani.Domain.Enums;
using Microsoft.Extensions.DependencyInjection;

namespace Dakkani.Tests;

public class MandatoryAccountingScenarioTests
{
    /// <summary>
    /// Section 23 Mandatory 10-Step Accounting Verification Scenario.
    /// Every single balance must match hand-verified arithmetic and Trial Balance must equal zero variance.
    /// </summary>
    [Fact]
    public async Task Mandatory_TenStep_AccountingScenario_MatchesEveryExactDecimalBalance()
    {
        await using var host = await TestHost.CreateAsync();
        var stores = host.Services.GetRequiredService<IStoreService>();
        var units = host.Services.GetRequiredService<IUnitService>();
        var products = host.Services.GetRequiredService<IProductService>();
        var inventory = host.Services.GetRequiredService<IInventoryService>();
        var customers = host.Services.GetRequiredService<ICustomerService>();
        var suppliers = host.Services.GetRequiredService<ISupplierService>();
        var sales = host.Services.GetRequiredService<ISalesService>();
        var purchases = host.Services.GetRequiredService<IPurchaseService>();
        var cashbox = host.Services.GetRequiredService<ICashboxService>();
        var expenses = host.Services.GetRequiredService<IExpenseService>();
        var accounting = host.Services.GetRequiredService<IAccountingService>();
        var reports = host.Services.GetRequiredService<IReportingService>();

        var store = (await stores.CreateStoreAsync("دكان الاختبار المحاسبي", "777000000", "صنعاء")).Data!;
        var piece = (await units.GetAllAsync(store.Id)).First(u => u.Name == "قطعة");
        var customer = (await customers.CreateAsync(new PartyCreateRequest(store.Id, "أحمد الزبون", "777111111"))).Data!;
        var supplier = (await suppliers.CreateAsync(new PartyCreateRequest(store.Id, "شركة التوريد", "777222222"))).Data!;
        var elecCategory = (await expenses.GetCategoriesAsync(store.Id)).First(c => c.Name == "الكهرباء");

        // 1. إضافة صنف بتكلفة 500 ريال وسعر بيع 700 ريال
        var item = (await products.CreateAsync(new ProductCreateRequest(
            store.Id, "صنف اختباري", "TST-1", "1000001", null, piece.Id, 500m, 700m, 2m, OpeningQuantity: 0m))).Data!;

        // 2. إدخال 10 قطع إلى المخزون
        Assert.True((await inventory.RecordStockInAsync(new StockInRequest(
            store.Id, item.Id, piece.Id, 10m, 500m, StockMovementType.OpeningBalance, "إدخال 10 قطع افتتاحي"))).IsSuccess);
        Assert.Equal(10m, (await products.GetByIdAsync(store.Id, item.Id))!.CurrentQuantity);
        Assert.Equal(500m, (await products.GetByIdAsync(store.Id, item.Id))!.AverageCost);

        // 3. بيع قطعتين نقداً -> Sales=1400, COGS=1000, Cash=1400, Stock=8
        var cashSale = await sales.PostSaleAsync(new SaleCreateRequest(
            store.Id, null, PaymentMethod.Cash, 0m, 1400m,
            [new SaleLineInput(item.Id, piece.Id, 2m, 700m)]));
        Assert.True(cashSale.IsSuccess);
        Assert.Equal(8m, (await products.GetByIdAsync(store.Id, item.Id))!.CurrentQuantity);
        Assert.Equal(1400m, (await cashbox.GetSummaryAsync(store.Id)).CurrentBalance);

        // 4. بيع قطعة واحدة بالآجل -> Sales+=700 (2100), COGS+=500 (1500), Debt=700, Stock=7
        var creditSale = await sales.PostSaleAsync(new SaleCreateRequest(
            store.Id, customer.Id, PaymentMethod.Credit, 0m, 0m,
            [new SaleLineInput(item.Id, piece.Id, 1m, 700m)]));
        Assert.True(creditSale.IsSuccess);
        Assert.Equal(7m, (await products.GetByIdAsync(store.Id, item.Id))!.CurrentQuantity);
        Assert.Equal(700m, (await customers.GetByIdAsync(store.Id, customer.Id))!.CurrentBalance);

        // 5. تحصيل جزء من دين الزبون (300 ريال) -> Debt=400, Cash=1700, Sales STILL 2100!
        var collect = await customers.CollectDebtAsync(new PartyPaymentRequest(store.Id, customer.Id, 300m));
        Assert.True(collect.IsSuccess);
        Assert.Equal(400m, (await customers.GetByIdAsync(store.Id, customer.Id))!.CurrentBalance);
        Assert.Equal(1700m, (await cashbox.GetSummaryAsync(store.Id)).CurrentBalance);

        var plAfterCollect = await accounting.GetProfitAndLossAsync(store.Id, DateTime.UtcNow.AddDays(-1), DateTime.UtcNow.AddDays(1));
        Assert.Equal(2100m, plAfterCollect.NetSales); // Debt collection MUST NOT increase sales!
        Assert.Equal(600m, plAfterCollect.NetProfit); // 2100 - 1500 = 600 (NO double-counting!)

        // 6. شراء 5 قطع جديدة بسعر تكلفة مختلف (620 ريال) بالآجل -> SupplierPayable=3100, Stock=12
        // New AvgCost = (7*500 + 5*620) / 12 = (3500 + 3100) / 12 = 6600 / 12 = 550.0000
        var purchase = await purchases.PostPurchaseAsync(new PurchaseCreateRequest(
            store.Id, supplier.Id, "SUP-99", PaymentMethod.Credit, 0m, 0m,
            [new PurchaseLineInput(item.Id, piece.Id, 5m, 620m)]));
        Assert.True(purchase.IsSuccess);
        var prodAfterBuy = await products.GetByIdAsync(store.Id, item.Id);
        Assert.Equal(12m, prodAfterBuy!.CurrentQuantity);
        Assert.Equal(550.0000m, prodAfterBuy.AverageCost);
        Assert.Equal(3100m, (await suppliers.GetByIdAsync(store.Id, supplier.Id))!.CurrentBalance);

        // Merchandise purchase must NOT appear as operating expense!
        var plAfterBuy = await accounting.GetProfitAndLossAsync(store.Id, DateTime.UtcNow.AddDays(-1), DateTime.UtcNow.AddDays(1));
        Assert.Equal(0m, plAfterBuy.OperatingExpenses);

        // 7. تسجيل مصروف نقدي (200 ريال كهرباء) -> Cash=1500, OpEx=200
        var exp = await expenses.CreateExpenseAsync(new ExpenseCreateRequest(
            store.Id, elecCategory.Id, 200m, PaymentMethod.Cash, "فاتورة كهرباء المحل"));
        Assert.True(exp.IsSuccess);
        Assert.Equal(1500m, (await cashbox.GetSummaryAsync(store.Id)).CurrentBalance);

        // 8. تنفيذ مرتجع بيع (إرجاع 1 قطعة من الفاتورة النقدية -> رد 700 نقداً)
        // NetSales = 2100 - 700 = 1400
        // COGS = 1500 - 500 = 1000
        // GrossProfit = 1400 - 1000 = 400
        // NetProfit = 400 - 200 = 200
        // Cash = 1500 - 700 = 800
        // Stock = 12 + 1 = 13
        var cashSaleDetail = await sales.GetInvoiceDetailAsync(store.Id, cashSale.Data!.Id);
        var firstItem = cashSaleDetail!.Items.First();
        var ret = await sales.ReturnSaleAsync(new SaleReturnRequest(
            store.Id, cashSale.Data.Id, [new SaleReturnLineInput(firstItem.Id, 1m)], RefundAsCash: true, Reason: "مرتجع عميل"));
        Assert.True(ret.IsSuccess);

        Assert.Equal(13m, (await products.GetByIdAsync(store.Id, item.Id))!.CurrentQuantity);
        Assert.Equal(800m, (await cashbox.GetSummaryAsync(store.Id)).CurrentBalance);

        // 9. إجراء جرد فعلي (الكمية الفعلية 12 بدلاً من 13 -> عجز -1 قطعة)
        var countSession = (await inventory.StartStockCountAsync(store.Id, "جرد إقفال")).Data!;
        Assert.True((await inventory.SaveStockCountLinesAsync(store.Id, countSession.Id, [new StockCountLineInput(item.Id, 12m, "عجز جرد قطعة واحدة")])).IsSuccess);
        Assert.True((await inventory.CompleteStockCountAsync(store.Id, countSession.Id)).IsSuccess);
        Assert.Equal(12m, (await products.GetByIdAsync(store.Id, item.Id))!.CurrentQuantity);

        // 10. إقفال اليوم ومطابقة الرصيد المتوقع (800) مع الفعلي (800) -> فرق 0
        var close = await cashbox.CloseDayAsync(new DailyCloseRequest(store.Id, null, 800m, "مطابق تماماً"));
        Assert.True(close.IsSuccess);
        Assert.Equal(800m, close.Data!.ExpectedBalance);
        Assert.Equal(800m, close.Data.ActualCountedBalance);
        Assert.Equal(0m, close.Data.VarianceAmount);

        // Final strict accounting reconciliation assertions
        var finalPl = await accounting.GetProfitAndLossAsync(store.Id, DateTime.UtcNow.AddDays(-1), DateTime.UtcNow.AddDays(1));
        Assert.Equal(2100m, finalPl.GrossSales);
        Assert.Equal(700m, finalPl.SalesReturns);
        Assert.Equal(1400m, finalPl.NetSales);
        Assert.Equal(1000m, finalPl.CostOfGoodsSold);
        Assert.Equal(400m, finalPl.GrossProfit);
        Assert.Equal(200m, finalPl.OperatingExpenses);
        Assert.Equal(200m, finalPl.NetProfit);
        Assert.Equal(800m, finalPl.CashboxBalance);
        Assert.Equal(400m, finalPl.TotalCustomerDebts);
        Assert.Equal(3100m, finalPl.TotalSupplierPayables);

        // Double-entry Trial Balance MUST strictly balance (Total Debits == Total Credits)!
        var trial = await accounting.GetTrialBalanceAsync(store.Id);
        Assert.Equal(trial.Sum(x => x.TotalDebit), trial.Sum(x => x.TotalCredit));

        // Verify ALL 15 reports execute cleanly without error!
        foreach (ReportKind kind in Enum.GetValues<ReportKind>())
        {
            var report = await reports.GenerateReportAsync(store.Id, kind, DateTime.UtcNow.AddDays(-30), DateTime.UtcNow.AddDays(1));
            Assert.NotNull(report);
            Assert.NotEmpty(report.Columns);
        }
    }

    [Fact]
    public async Task CapitalDeposit_VoidSale_And_PurchaseReturn_MaintainBalancedLedger()
    {
        await using var host = await TestHost.CreateAsync();
        var stores = host.Services.GetRequiredService<IStoreService>();
        var units = host.Services.GetRequiredService<IUnitService>();
        var products = host.Services.GetRequiredService<IProductService>();
        var suppliers = host.Services.GetRequiredService<ISupplierService>();
        var cashbox = host.Services.GetRequiredService<ICashboxService>();
        var purchases = host.Services.GetRequiredService<IPurchaseService>();
        var sales = host.Services.GetRequiredService<ISalesService>();
        var accounting = host.Services.GetRequiredService<IAccountingService>();

        var store = (await stores.CreateStoreAsync("متجر القيود", null, null)).Data!;
        var piece = (await units.GetAllAsync(store.Id)).First(u => u.Name == "قطعة");
        var supplier = (await suppliers.CreateAsync(new PartyCreateRequest(store.Id, "مورد أول"))).Data!;
        var prod = (await products.CreateAsync(new ProductCreateRequest(
            store.Id, "سماعة", "HD-1", "5001", null, piece.Id, 1000m, 1500m, 2m))).Data!;

        // Capital deposit 10,000 is NOT revenue!
        var cap = await cashbox.RecordManualEntryAsync(new CashboxManualEntryRequest(
            store.Id, null, CashTransactionType.CapitalDeposit, 10000m, "رأس مال بداية النشاط"));
        Assert.True(cap.IsSuccess);

        var plAfterCap = await accounting.GetProfitAndLossAsync(store.Id, DateTime.UtcNow.AddDays(-1), DateTime.UtcNow.AddDays(1));
        Assert.Equal(0m, plAfterCap.NetSales);
        Assert.Equal(0m, plAfterCap.NetProfit);
        Assert.Equal(10000m, plAfterCap.CashboxBalance);

        // Purchase 5 @ 1000 credit (5000 payable)
        var pur = (await purchases.PostPurchaseAsync(new PurchaseCreateRequest(
            store.Id, supplier.Id, "P-10", PaymentMethod.Credit, 0m, 0m,
            [new PurchaseLineInput(prod.Id, piece.Id, 5m, 1000m)]))).Data!;

        // Sell 2 cash (3000) then VOID the sale with accounting reversal
        var sale = (await sales.PostSaleAsync(new SaleCreateRequest(
            store.Id, null, PaymentMethod.Cash, 0m, 3000m,
            [new SaleLineInput(prod.Id, piece.Id, 2m, 1500m)]))).Data!;
        Assert.True((await sales.VoidSaleAsync(store.Id, sale.Id, "خطأ إدخال")).IsSuccess);
        Assert.Equal(5m, (await products.GetByIdAsync(store.Id, prod.Id))!.CurrentQuantity);
        Assert.Equal(10000m, (await cashbox.GetSummaryAsync(store.Id)).CurrentBalance);

        // Return 1 piece to supplier reducing payable from 5000 to 4000
        var purDetail = await purchases.GetInvoiceDetailAsync(store.Id, pur.Id);
        Assert.True((await purchases.ReturnPurchaseAsync(new PurchaseReturnRequest(
            store.Id, pur.Id, [new PurchaseReturnLineInput(purDetail!.Items.First().Id, 1m)], ReceiveAsCash: false))).IsSuccess);
        Assert.Equal(4m, (await products.GetByIdAsync(store.Id, prod.Id))!.CurrentQuantity);
        Assert.Equal(4000m, (await suppliers.GetByIdAsync(store.Id, supplier.Id))!.CurrentBalance);

        // Trial Balance MUST still be perfectly balanced!
        var trial = await accounting.GetTrialBalanceAsync(store.Id);
        Assert.Equal(trial.Sum(x => x.TotalDebit), trial.Sum(x => x.TotalCredit));
    }
}
