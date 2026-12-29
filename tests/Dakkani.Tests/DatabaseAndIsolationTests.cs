using Dakkani.Application.Abstractions;
using Dakkani.Data;
using Dakkani.Domain.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Dakkani.Tests;

public class DatabaseAndIsolationTests
{
    [Fact]
    public async Task InitializeAsync_CreatesWalSqliteDatabaseAndPassesIntegrityCheck()
    {
        await using var host = await TestHost.CreateAsync();
        var paths = host.Services.GetRequiredService<IAppPaths>();
        var initializer = host.Services.GetRequiredService<IDatabaseInitializer>();
        var dbFactory = host.Services.GetRequiredService<IDbContextFactory<DakkaniDbContext>>();

        Assert.True(File.Exists(paths.DatabaseFilePath));
        Assert.True(await initializer.VerifyIntegrityAsync());

        await using var db = await dbFactory.CreateDbContextAsync();
        await db.Database.OpenConnectionAsync();
        await using var cmd = db.Database.GetDbConnection().CreateCommand();
        cmd.CommandText = "PRAGMA journal_mode;";
        var mode = (await cmd.ExecuteScalarAsync())?.ToString();
        Assert.Equal("wal", mode, ignoreCase: true);

        cmd.CommandText = "SELECT Version FROM __DakkaniSchemaInfo LIMIT 1;";
        var version = Convert.ToInt64(await cmd.ExecuteScalarAsync());
        Assert.Equal(1L, version);
    }

    [Fact]
    public async Task MultiStore_SeedsIndependentDefaultsAndIsolatesDocumentSequences()
    {
        await using var host = await TestHost.CreateAsync();
        var storeService = host.Services.GetRequiredService<IStoreService>();
        var seqGen = host.Services.GetRequiredService<ISequenceGenerator>();
        var dbFactory = host.Services.GetRequiredService<IDbContextFactory<DakkaniDbContext>>();

        var storeARes = await storeService.CreateStoreAsync("بقالة الأمل", "777000111", "صنعاء");
        var storeBRes = await storeService.CreateStoreAsync("عطورات النخبة", "777000222", "عدن");

        Assert.True(storeARes.IsSuccess && storeBRes.IsSuccess);
        var storeA = storeARes.Data!;
        var storeB = storeBRes.Data!;

        await using var db = await dbFactory.CreateDbContextAsync();
        Assert.Equal(1, await db.CashBoxes.CountAsync(x => x.StoreId == storeA.Id));
        Assert.Equal(1, await db.CashBoxes.CountAsync(x => x.StoreId == storeB.Id));
        Assert.Equal(8, await db.Units.CountAsync(x => x.StoreId == storeA.Id));
        Assert.Equal(9, await db.ExpenseCategories.CountAsync(x => x.StoreId == storeA.Id));
        Assert.Equal(9, await db.Accounts.CountAsync(x => x.StoreId == storeA.Id));

        // Sequences must be strictly isolated per store!
        Assert.Equal("INV-000001", await seqGen.NextNumberAsync(storeA.Id, DocumentType.SaleInvoice));
        Assert.Equal("INV-000002", await seqGen.NextNumberAsync(storeA.Id, DocumentType.SaleInvoice));
        Assert.Equal("INV-000001", await seqGen.NextNumberAsync(storeB.Id, DocumentType.SaleInvoice));
    }

    [Fact]
    public async Task Dashboard_ReturnsStrictZerosOnNewStore_NoMockData()
    {
        await using var host = await TestHost.CreateAsync();
        var storeService = host.Services.GetRequiredService<IStoreService>();
        var dashboard = host.Services.GetRequiredService<IDashboardSummaryService>();

        var store = (await storeService.CreateStoreAsync("متجر جديد", null, null)).Data!;
        var snap = await dashboard.GetSnapshotAsync(store.Id);

        Assert.Equal(0m, snap.TodaySales);
        Assert.Equal(0m, snap.TodayNetProfit);
        Assert.Equal(0m, snap.CashboxBalance);
        Assert.Equal(0m, snap.CustomerDebts);
        Assert.Equal(0m, snap.SupplierPayables);
        Assert.Equal(0m, snap.InventoryValue);
        Assert.Equal(0, snap.ProductCount);
        Assert.Equal(0, snap.LowStockCount);
        Assert.Equal(9, snap.AccountsCount);
        Assert.Equal(9, snap.Accounts.Count);
        Assert.Contains(snap.Accounts, a => a.Code == "1010" && a.AccountTypeArabic == "أصول");
        Assert.Equal(0, snap.UsersCount);
        Assert.Empty(snap.Users);
    }
}
