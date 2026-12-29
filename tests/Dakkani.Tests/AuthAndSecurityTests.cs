using Dakkani.Application.Abstractions;
using Dakkani.Domain.Enums;
using Dakkani.Domain.Security;
using Microsoft.Extensions.DependencyInjection;

namespace Dakkani.Tests;

public class AuthAndSecurityTests
{
    [Fact]
    public void PasswordHasher_GeneratesUniqueSaltsAndVerifiesCorrectly()
    {
        var hasher = new Dakkani.Infrastructure.Security.Pbkdf2PasswordHasher();
        var (hash1, salt1) = hasher.HashPassword("Strong@123");
        var (hash2, salt2) = hasher.HashPassword("Strong@123");

        Assert.NotEqual(salt1, salt2);
        Assert.NotEqual(hash1, hash2);
        Assert.True(hasher.VerifyPassword("Strong@123", hash1, salt1));
        Assert.False(hasher.VerifyPassword("Wrong@123", hash1, salt1));
        Assert.False(hasher.VerifyPassword("Strong@123", hash1, salt2));
    }

    [Fact]
    public async Task FirstRun_Login_Lockout_ChangePassword_And_AuditFlow()
    {
        await using var host = await TestHost.CreateAsync();
        var auth = host.Services.GetRequiredService<IAuthService>();
        var session = host.Services.GetRequiredService<ICurrentSession>();
        var audit = host.Services.GetRequiredService<IAuditService>();

        Assert.True(await auth.IsFirstRunRequiredAsync());

        // Reject mismatched passwords
        var badSetup = await auth.SetupFirstRunAsync(new FirstRunSetupRequest(
            "دكان الخير", "777111222", "صنعاء", "أحمد محمد", "admin", "123456", "654321"));
        Assert.False(badSetup.IsSuccess);

        // Succeed first run
        var setup = await auth.SetupFirstRunAsync(new FirstRunSetupRequest(
            "دكان الخير", "777111222", "صنعاء", "أحمد محمد", "admin", "Admin@123", "Admin@123"));
        Assert.True(setup.IsSuccess);
        Assert.False(await auth.IsFirstRunRequiredAsync());
        Assert.True(session.IsAuthenticated);
        Assert.True(session.HasPermission(PermissionKeys.UsersManage));

        var storeId = setup.Data.Store.Id;

        // Second setup attempt must be refused
        var repeatSetup = await auth.SetupFirstRunAsync(new FirstRunSetupRequest(
            "محل ثاني", null, null, "آخر", "admin2", "Admin@123", "Admin@123"));
        Assert.False(repeatSetup.IsSuccess);

        // Lock and unlock
        await auth.LockAsync();
        Assert.True(session.IsLocked);
        Assert.False(session.HasPermission(PermissionKeys.PosSell));
        Assert.False((await auth.UnlockAsync("WrongPass")).IsSuccess);
        Assert.True((await auth.UnlockAsync("Admin@123")).IsSuccess);
        Assert.False(session.IsLocked);

        // Change password
        var chPass = await auth.ChangePasswordAsync(new ChangePasswordRequest("Admin@123", "NewPass@99", "NewPass@99"));
        Assert.True(chPass.IsSuccess);
        await auth.LogoutAsync();
        Assert.False(session.IsAuthenticated);

        // Old password fails, new password succeeds
        Assert.False((await auth.LoginAsync(new LoginRequest(storeId, "admin", "Admin@123", true))).IsSuccess);
        Assert.True((await auth.LoginAsync(new LoginRequest(storeId, "admin", "NewPass@99", true))).IsSuccess);

        // Audit logs must be recorded
        var logs = await audit.GetRecentAsync(storeId);
        Assert.True(logs.Count >= 5);
    }

    [Fact]
    public async Task Login_LocksAccountAfterFiveFailedAttempts()
    {
        await using var host = await TestHost.CreateAsync();
        var auth = host.Services.GetRequiredService<IAuthService>();
        var setup = await auth.SetupFirstRunAsync(new FirstRunSetupRequest(
            "متجر الأمان", null, null, "المدير", "owner", "Secret@1", "Secret@1"));
        var storeId = setup.Data.Store.Id;
        await auth.LogoutAsync();

        for (var i = 0; i < 5; i++)
        {
            var fail = await auth.LoginAsync(new LoginRequest(storeId, "owner", "wrong", false));
            Assert.False(fail.IsSuccess);
        }

        // Even with the right password, account should now be temporarily locked.
        var lockedAttempt = await auth.LoginAsync(new LoginRequest(storeId, "owner", "Secret@1", false));
        Assert.False(lockedAttempt.IsSuccess);
        Assert.Contains("مقفل", lockedAttempt.ErrorMessage);
    }

    [Fact]
    public async Task UserService_EnforcesRoleDefaultsAndProtectsLastActiveAdmin()
    {
        await using var host = await TestHost.CreateAsync();
        var auth = host.Services.GetRequiredService<IAuthService>();
        var userService = host.Services.GetRequiredService<IUserService>();
        var session = host.Services.GetRequiredService<ICurrentSession>();

        var setup = await auth.SetupFirstRunAsync(new FirstRunSetupRequest(
            "متجر الفريق", null, null, "المدير", "admin", "Admin@123", "Admin@123"));
        var storeId = setup.Data.Store.Id;
        var adminId = setup.Data.AdminUser.Id;

        // Cannot disable last active Admin
        var disableLastAdmin = await userService.SetUserActiveStateAsync(adminId, false);
        Assert.False(disableLastAdmin.IsSuccess);

        // Create cashier user
        var cashierRes = await userService.CreateUserAsync(storeId, "سالم علي", "salem", "Cash@123", UserRole.Cashier);
        Assert.True(cashierRes.IsSuccess);

        // Cashier logs in: must NOT have sensitive report/admin permissions
        await auth.LogoutAsync();
        var loginCashier = await auth.LoginAsync(new LoginRequest(storeId, "salem", "Cash@123", false));
        Assert.True(loginCashier.IsSuccess);
        Assert.True(session.HasPermission(PermissionKeys.PosSell));
        Assert.False(session.HasPermission(PermissionKeys.UsersManage));
        Assert.False(session.HasPermission(PermissionKeys.ReportsFinancialSensitive));
    }
}
