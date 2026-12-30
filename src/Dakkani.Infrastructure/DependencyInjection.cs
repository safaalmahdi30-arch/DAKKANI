using Dakkani.Application.Abstractions;
using Dakkani.Application.Services;
using Dakkani.Data;
using Dakkani.Data.Services;
using Dakkani.Infrastructure.Logging;
using Dakkani.Infrastructure.Security;
using Dakkani.Infrastructure.Storage;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Dakkani.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddDakkaniServices(
        this IServiceCollection services,
        string? customDataRoot = null)
    {
        var appPaths = new AppPaths(customDataRoot);
        appPaths.EnsureDirectoriesExist();

        var connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = appPaths.DatabaseFilePath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Cache = SqliteCacheMode.Shared,
            DefaultTimeout = 10
        }.ToString();

        services.AddSingleton<IAppPaths>(appPaths);
        services.AddSingleton<IErrorLogger, FileErrorLogger>();
        services.AddSingleton<IPasswordHasher, Pbkdf2PasswordHasher>();
        services.AddSingleton<ICurrentSession, CurrentSession>();
        services.AddSingleton<ILocalPreferencesService, LocalPreferencesService>();

        services.AddDbContextFactory<DakkaniDbContext>(options =>
        {
            options.UseSqlite(connectionString);
        });

        services.AddSingleton<IDatabaseInitializer, DatabaseInitializer>();
        services.AddSingleton<ISequenceGenerator, SequenceGenerator>();
        services.AddSingleton<IAuditService, AuditService>();
        services.AddSingleton<IStoreService, StoreService>();
        services.AddSingleton<IAuthService, AuthService>();
        services.AddSingleton<IUserService, UserService>();
        services.AddSingleton<IBackupService, SqliteBackupService>();
        services.AddSingleton<IDashboardSummaryService, DashboardSummaryService>();
        services.AddSingleton<ICategoryService, CategoryService>();
        services.AddSingleton<IUnitService, UnitService>();
        services.AddSingleton<IProductService, ProductService>();
        services.AddSingleton<IInventoryService, InventoryService>();
        services.AddSingleton<ICustomerService, CustomerService>();
        services.AddSingleton<ISupplierService, SupplierService>();
        services.AddSingleton<ISalesService, SalesService>();
        services.AddSingleton<IPurchaseService, PurchaseService>();
        services.AddSingleton<ICashboxService, CashboxService>();
        services.AddSingleton<IExpenseService, ExpenseService>();
        services.AddSingleton<IAccountingService, AccountingService>();
        services.AddSingleton<IReportingService, ReportingService>();

        return services;
    }
}
