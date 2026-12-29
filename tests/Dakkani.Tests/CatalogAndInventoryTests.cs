using Dakkani.Application.Abstractions;
using Dakkani.Domain.Enums;
using Microsoft.Extensions.DependencyInjection;

namespace Dakkani.Tests;

public class CatalogAndInventoryTests
{
    [Fact]
    public async Task CategoriesAndUnits_EnforceUniquenessAndBlockDeleteWhenReferenced()
    {
        await using var host = await TestHost.CreateAsync();
        var storeService = host.Services.GetRequiredService<IStoreService>();
        var catService = host.Services.GetRequiredService<ICategoryService>();
        var unitService = host.Services.GetRequiredService<IUnitService>();
        var prodService = host.Services.GetRequiredService<IProductService>();

        var store = (await storeService.CreateStoreAsync("بقالة الوحدة", null, null)).Data!;
        var units = await unitService.GetAllAsync(store.Id);
        var pieceUnit = units.First(u => u.Name == "قطعة");

        var cat = (await catService.CreateAsync(new CategoryRequest(store.Id, "مشروبات"))).Data!;
        // Duplicate category name must fail
        Assert.False((await catService.CreateAsync(new CategoryRequest(store.Id, "مشروبات"))).IsSuccess);

        // Attach a product referencing category & unit
        var prod = await prodService.CreateAsync(new ProductCreateRequest(
            store.Id, "عصير مانجو", null, "6281000001", cat.Id, pieceUnit.Id, 150m, 250m, 5m));
        Assert.True(prod.IsSuccess);

        // Deleting referenced category or base unit must be blocked
        Assert.False((await catService.DeleteAsync(store.Id, cat.Id)).IsSuccess);
        Assert.False((await unitService.DeleteAsync(store.Id, pieceUnit.Id)).IsSuccess);

        // Unreferenced custom category & unit can be deleted cleanly
        var tempCat = (await catService.CreateAsync(new CategoryRequest(store.Id, "تصنيف مؤقت"))).Data!;
        Assert.True((await catService.DeleteAsync(store.Id, tempCat.Id)).IsSuccess);

        var tempUnit = (await unitService.CreateAsync(new UnitRequest(store.Id, "شوال"))).Data!;
        Assert.True((await unitService.DeleteAsync(store.Id, tempUnit.Id)).IsSuccess);
    }

    [Fact]
    public async Task Products_EnforceUniqueBarcodesPerStoreAndIsolateStores()
    {
        await using var host = await TestHost.CreateAsync();
        var storeService = host.Services.GetRequiredService<IStoreService>();
        var unitService = host.Services.GetRequiredService<IUnitService>();
        var prodService = host.Services.GetRequiredService<IProductService>();

        var storeA = (await storeService.CreateStoreAsync("محل أ", null, null)).Data!;
        var storeB = (await storeService.CreateStoreAsync("محل ب", null, null)).Data!;
        var unitA = (await unitService.GetAllAsync(storeA.Id)).First(u => u.Name == "قطعة");
        var cartonA = (await unitService.GetAllAsync(storeA.Id)).First(u => u.Name == "كرتون");
        var unitB = (await unitService.GetAllAsync(storeB.Id)).First(u => u.Name == "قطعة");

        var first = await prodService.CreateAsync(new ProductCreateRequest(
            storeA.Id, "شاي أحمر", "TEA-1", "111222333", null, unitA.Id, 500m, 700m, 5m,
            AdditionalUnits: [new ProductUnitInput(cartonA.Id, 12m, Barcode: "111222999")],
            Variants: [new ProductVariantInput("أحمر 250 جم", Color: "أحمر", Size: "250 جم", Barcode: "111222888")]));
        Assert.True(first.IsSuccess);

        // Duplicate against main barcode, unit barcode, and variant barcode in SAME store must fail
        Assert.False((await prodService.CreateAsync(new ProductCreateRequest(storeA.Id, "مكرر 1", null, "111222333", null, unitA.Id, 100m, 200m, 1m))).IsSuccess);
        Assert.False((await prodService.CreateAsync(new ProductCreateRequest(storeA.Id, "مكرر 2", null, "111222999", null, unitA.Id, 100m, 200m, 1m))).IsSuccess);
        Assert.False((await prodService.CreateAsync(new ProductCreateRequest(storeA.Id, "مكرر 3", null, "111222888", null, unitA.Id, 100m, 200m, 1m))).IsSuccess);

        // Lookup by unit barcode finds the parent product
        var found = await prodService.FindByBarcodeOrCodeAsync(storeA.Id, "111222999");
        Assert.NotNull(found);
        Assert.Equal(first.Data!.Id, found!.Id);

        // SAME barcode in a DIFFERENT store must succeed (strict store isolation)
        var otherStoreProd = await prodService.CreateAsync(new ProductCreateRequest(
            storeB.Id, "شاي محل ب", "TEA-1", "111222333", null, unitB.Id, 480m, 680m, 5m));
        Assert.True(otherStoreProd.IsSuccess);
    }

    [Fact]
    public async Task Inventory_TracksMovingWeightedAverage_UnitConversion_PriceHistory_AndPreventsNegativeStock()
    {
        await using var host = await TestHost.CreateAsync();
        var storeService = host.Services.GetRequiredService<IStoreService>();
        var unitService = host.Services.GetRequiredService<IUnitService>();
        var prodService = host.Services.GetRequiredService<IProductService>();
        var invService = host.Services.GetRequiredService<IInventoryService>();
        var dashboard = host.Services.GetRequiredService<IDashboardSummaryService>();

        var store = (await storeService.CreateStoreAsync("بقالة الحسابات", null, null)).Data!;
        var units = await unitService.GetAllAsync(store.Id);
        var piece = units.First(u => u.Name == "قطعة");
        var carton = units.First(u => u.Name == "كرتون");

        // Create product with 10 opening pieces @ 500 YER, 1 Carton = 12 pieces
        var created = (await prodService.CreateAsync(new ProductCreateRequest(
            store.Id, "حليب مجفف", "MLK-1", "900001", null, piece.Id, 500m, 700m, 5m,
            OpeningQuantity: 10m,
            AdditionalUnits: [new ProductUnitInput(carton.Id, 12m)]))).Data!;

        // Receive 1 Carton (12 pieces) for 7,440 YER (= 620 per piece)
        // Expected AvgCost = (10*500 + 12*620) / 22 = (5000 + 7440) / 22 = 12440 / 22 = 565.4545
        var inRes = await invService.RecordStockInAsync(new StockInRequest(
            store.Id, created.Id, carton.Id, 1m, 7440m, StockMovementType.PurchaseIn, "دفعة كرتون جديد"));
        Assert.True(inRes.IsSuccess);

        var updated = await prodService.GetByIdAsync(store.Id, created.Id);
        Assert.Equal(22m, updated!.CurrentQuantity);
        Assert.Equal(565.4545m, updated.AverageCost);

        // Damaged 2 pieces -> 20 remaining
        var outRes = await invService.RecordStockOutAsync(new StockOutRequest(
            store.Id, created.Id, piece.Id, 2m, StockMovementType.DamagedOrLost, "تالف أثناء النقل"));
        Assert.True(outRes.IsSuccess);
        Assert.Equal(20m, (await prodService.GetByIdAsync(store.Id, created.Id))!.CurrentQuantity);

        // Trying to remove 25 pieces when only 20 exist must FAIL (no negative stock!)
        var negRes = await invService.RecordStockOutAsync(new StockOutRequest(
            store.Id, created.Id, piece.Id, 25m, StockMovementType.ManualOut, "سحب زائد"));
        Assert.False(negRes.IsSuccess);

        // Update sale price -> must log PriceHistory
        var editRes = await prodService.UpdateAsync(new ProductUpdateRequest(
            created.Id, store.Id, created.Name, created.Code, created.Barcode, null, piece.Id,
            updated.PurchasePrice, 750m, 5m, PriceChangeReason: "ارتفاع سعر السوق"));
        Assert.True(editRes.IsSuccess);

        var priceHistory = await prodService.GetPriceHistoryAsync(store.Id, created.Id);
        Assert.Contains(priceHistory, h => h.ChangeType == "SalePrice" && h.OldPrice == 700m && h.NewPrice == 750m);
        Assert.Contains(priceHistory, h => h.ChangeType == "AverageCost" && h.OldPrice == 500m && h.NewPrice == 565.4545m);

        // Dashboard reflects REAL inventory metrics (20 * 565.4545 = 11309.09)
        var snap = await dashboard.GetSnapshotAsync(store.Id);
        Assert.Equal(1, snap.ProductCount);
        Assert.Equal(11309.09m, snap.InventoryValue);
        Assert.Equal(0, snap.LowStockCount);

        // Movements ledger must contain all 3 documented movements
        var movements = await invService.GetMovementsAsync(new StockMovementFilter(store.Id, ProductId: created.Id));
        Assert.Equal(3, movements.Count);

        // Deleting a product WITH movements must only deactivate it (preserve history)
        Assert.True((await prodService.DeleteOrDeactivateAsync(store.Id, created.Id)).IsSuccess);
        var afterDeactivate = await prodService.GetByIdAsync(store.Id, created.Id);
        Assert.NotNull(afterDeactivate);
        Assert.False(afterDeactivate!.IsActive);
    }

    [Fact]
    public async Task StockCountSession_RecordsVarianceAdjustmentMovementsAndUpdatesAlerts()
    {
        await using var host = await TestHost.CreateAsync();
        var storeService = host.Services.GetRequiredService<IStoreService>();
        var unitService = host.Services.GetRequiredService<IUnitService>();
        var prodService = host.Services.GetRequiredService<IProductService>();
        var invService = host.Services.GetRequiredService<IInventoryService>();

        var store = (await storeService.CreateStoreAsync("متجر الجرد", null, null)).Data!;
        var piece = (await unitService.GetAllAsync(store.Id)).First(u => u.Name == "قطعة");
        var p = (await prodService.CreateAsync(new ProductCreateRequest(
            store.Id, "زيت طبخ", "OIL-1", "777001", null, piece.Id, 1200m, 1500m, 5m, OpeningQuantity: 10m))).Data!;

        var sessionRes = await invService.StartStockCountAsync(store.Id, "جرد نهاية الشهر");
        Assert.True(sessionRes.IsSuccess);
        var session = sessionRes.Data!;
        Assert.Equal("CNT-000001", session.SessionNumber);

        // Actual counted quantity is 3 (shortage of -7, now below min stock 5!)
        Assert.True((await invService.SaveStockCountLinesAsync(
            store.Id, session.Id, [new StockCountLineInput(p.Id, 3m, "عجز جرد")])).IsSuccess);

        var completed = await invService.CompleteStockCountAsync(store.Id, session.Id);
        Assert.True(completed.IsSuccess);
        Assert.Equal(StockCountStatus.Completed, completed.Data!.Status);

        var afterCount = await prodService.GetByIdAsync(store.Id, p.Id);
        Assert.Equal(3m, afterCount!.CurrentQuantity);

        var movements = await invService.GetMovementsAsync(new StockMovementFilter(store.Id, ProductId: p.Id, MovementType: StockMovementType.InventoryCountAdjustment));
        Assert.Single(movements);
        Assert.Equal(-7m, movements[0].QuantityChangeBase);

        var alerts = await invService.GetLowStockAlertsAsync(store.Id);
        Assert.Single(alerts);
        Assert.Equal("منخفض", alerts[0].StockStatus);
    }

    [Fact]
    public async Task Products_CsvExportAndImport_RoundTripsArabicDataCleanly()
    {
        await using var host = await TestHost.CreateAsync();
        var storeService = host.Services.GetRequiredService<IStoreService>();
        var catService = host.Services.GetRequiredService<ICategoryService>();
        var unitService = host.Services.GetRequiredService<IUnitService>();
        var prodService = host.Services.GetRequiredService<IProductService>();
        var paths = host.Services.GetRequiredService<IAppPaths>();

        var storeA = (await storeService.CreateStoreAsync("محل تصدير", null, null)).Data!;
        var storeB = (await storeService.CreateStoreAsync("محل استيراد", null, null)).Data!;
        var cat = (await catService.CreateAsync(new CategoryRequest(storeA.Id, "أغذية"))).Data!;
        var piece = (await unitService.GetAllAsync(storeA.Id)).First(u => u.Name == "قطعة");

        await prodService.CreateAsync(new ProductCreateRequest(
            storeA.Id, "سكر ناعم 1 كجم", "SUG-1", "629000111", cat.Id, piece.Id, 600m, 750m, 4m, OpeningQuantity: 15m));

        var csvPath = Path.Combine(paths.DataRoot, "products_export.csv");
        var exportRes = await prodService.ExportToCsvAsync(storeA.Id, csvPath);
        Assert.True(exportRes.IsSuccess);
        Assert.True(File.Exists(csvPath));

        var importRes = await prodService.ImportFromCsvAsync(storeB.Id, csvPath);
        Assert.True(importRes.IsSuccess);
        Assert.Equal(1, importRes.Data!.ImportedCount);
        Assert.Equal(0, importRes.Data.SkippedCount);

        var importedList = await prodService.GetProductsAsync(new ProductFilter(storeB.Id));
        Assert.Single(importedList);
        Assert.Equal("سكر ناعم 1 كجم", importedList[0].Name);
        Assert.Equal("أغذية", importedList[0].CategoryName);
        Assert.Equal(15m, importedList[0].CurrentQuantity);
    }
}
