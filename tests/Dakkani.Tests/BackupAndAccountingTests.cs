using Dakkani.Application.Abstractions;
using Dakkani.Domain.Accounting;
using Dakkani.Domain.Common;
using Dakkani.Domain.Enums;
using Microsoft.Extensions.DependencyInjection;

namespace Dakkani.Tests;

public class BackupAndAccountingTests
{
    [Fact]
    public async Task BackupAndRestore_VerifiesIntegrityRejectsCorruptAndRestoresSafely()
    {
        await using var host = await TestHost.CreateAsync();
        var storeService = host.Services.GetRequiredService<IStoreService>();
        var backupService = host.Services.GetRequiredService<IBackupService>();
        var paths = host.Services.GetRequiredService<IAppPaths>();

        // Create Store 1
        var originalStore = (await storeService.CreateStoreAsync("المحل الأصلي", "777", "صنعاء")).Data!;

        // Take verified backup
        var backupResult = await backupService.CreateBackupAsync(label: "phase1_test");
        Assert.True(backupResult.IsSuccess);
        var backupFile = backupResult.Data!.FilePath;
        Assert.True(File.Exists(backupFile));

        var verifyOk = await backupService.VerifyIntegrityAsync(backupFile);
        Assert.True(verifyOk.IsSuccess && verifyOk.Data);

        // Corrupt file must be rejected
        var corruptPath = Path.Combine(paths.BackupsDirectory, "corrupt_test.db");
        await File.WriteAllBytesAsync(corruptPath, "NOT_A_VALID_SQLITE_DB"u8.ToArray());
        var verifyBad = await backupService.VerifyIntegrityAsync(corruptPath);
        Assert.False(verifyBad.IsSuccess && verifyBad.Data);
        var restoreBad = await backupService.RestoreBackupAsync(corruptPath);
        Assert.False(restoreBad.IsSuccess);

        // Mutate database after backup: rename Store 1 and add Store 2
        await storeService.UpdateStoreAsync(new StoreUpdateRequest(
            originalStore.Id, "اسم معدل بعد النسخة", "تجارتك بين يديك", "777", "صنعاء",
            null, null, 80, ThemeMode.Light, true, null, 15));
        await storeService.CreateStoreAsync("محل مضاف لاحقاً", "711", "إب");
        Assert.Equal(2, (await storeService.GetActiveStoresAsync()).Count);

        // Restore original backup -> should restore Store 1 original name and drop Store 2
        var restoreOk = await backupService.RestoreBackupAsync(backupFile);
        Assert.True(restoreOk.IsSuccess);

        var storesAfterRestore = await storeService.GetActiveStoresAsync();
        Assert.Single(storesAfterRestore);
        Assert.Equal("المحل الأصلي", storesAfterRestore[0].Name);

        // Confirm safety snapshot before restore was created automatically
        var allBackups = await backupService.ListBackupsAsync();
        Assert.Contains(allBackups, b => b.FileName.Contains("pre_restore_safety"));
    }

    [Fact]
    public void MovingWeightedAverage_And_NetProfit_UseExactDecimalArithmetic()
    {
        // Step 1: 10 units @ 500 = 5,000
        decimal qty = 10m;
        decimal avgCost = 500m;

        // Step 2: sell 3 units -> 7 units remaining @ 500
        qty -= 3m;
        Assert.Equal(7m, qty);

        // Step 3: purchase 5 new units @ 620 -> (7*500 + 5*620) / 12 = (3500 + 3100) / 12 = 6600 / 12 = 550.0000
        avgCost = MovingWeightedAverageCalculator.CalculateOnInbound(qty, avgCost, 5m, 620m);
        qty += 5m;

        Assert.Equal(12m, qty);
        Assert.Equal(550.0000m, avgCost);

        // Net profit = NetSales - COGS - OperatingExpenses
        // e.g. 2100 - 1500 - 300 = 300.00
        var netProfit = MovingWeightedAverageCalculator.CalculateNetProfit(2100m, 1500m, 300m);
        Assert.Equal(300.00m, netProfit);

        // Verify rounding uses AwayFromZero
        Assert.Equal(1.01m, MoneyRules.RoundAmount(1.005m));
    }
}
