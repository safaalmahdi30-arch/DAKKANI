using Dakkani.Domain.Common;
using Dakkani.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace Dakkani.Data;

public class DakkaniDbContext : DbContext
{
    public DakkaniDbContext(DbContextOptions<DakkaniDbContext> options) : base(options)
    {
    }

    // Stores & Auth
    public DbSet<Store> Stores => Set<Store>();
    public DbSet<AppUser> Users => Set<AppUser>();
    public DbSet<UserPermission> UserPermissions => Set<UserPermission>();
    public DbSet<AuditLog> AuditLogs => Set<AuditLog>();
    public DbSet<AppSetting> AppSettings => Set<AppSetting>();
    public DbSet<DocumentSequence> DocumentSequences => Set<DocumentSequence>();

    // Catalog
    public DbSet<Category> Categories => Set<Category>();
    public DbSet<UnitOfMeasure> Units => Set<UnitOfMeasure>();
    public DbSet<Product> Products => Set<Product>();
    public DbSet<ProductUnit> ProductUnits => Set<ProductUnit>();
    public DbSet<ProductVariant> ProductVariants => Set<ProductVariant>();
    public DbSet<ProductPriceHistory> ProductPriceHistories => Set<ProductPriceHistory>();

    // Inventory
    public DbSet<StockMovement> StockMovements => Set<StockMovement>();
    public DbSet<StockCountSession> StockCountSessions => Set<StockCountSession>();
    public DbSet<StockCountLine> StockCountLines => Set<StockCountLine>();

    // Parties
    public DbSet<Customer> Customers => Set<Customer>();
    public DbSet<CustomerLedgerEntry> CustomerLedgerEntries => Set<CustomerLedgerEntry>();
    public DbSet<Supplier> Suppliers => Set<Supplier>();
    public DbSet<SupplierLedgerEntry> SupplierLedgerEntries => Set<SupplierLedgerEntry>();

    // Sales & Purchases
    public DbSet<SaleInvoice> SaleInvoices => Set<SaleInvoice>();
    public DbSet<SaleInvoiceItem> SaleInvoiceItems => Set<SaleInvoiceItem>();
    public DbSet<SaleReturn> SaleReturns => Set<SaleReturn>();
    public DbSet<SaleReturnItem> SaleReturnItems => Set<SaleReturnItem>();
    public DbSet<PurchaseInvoice> PurchaseInvoices => Set<PurchaseInvoice>();
    public DbSet<PurchaseInvoiceItem> PurchaseInvoiceItems => Set<PurchaseInvoiceItem>();
    public DbSet<PurchaseReturn> PurchaseReturns => Set<PurchaseReturn>();
    public DbSet<PurchaseReturnItem> PurchaseReturnItems => Set<PurchaseReturnItem>();

    // Finance & Accounting
    public DbSet<CashBox> CashBoxes => Set<CashBox>();
    public DbSet<CashTransaction> CashTransactions => Set<CashTransaction>();
    public DbSet<DailyCashClose> DailyCashCloses => Set<DailyCashClose>();
    public DbSet<ExpenseCategory> ExpenseCategories => Set<ExpenseCategory>();
    public DbSet<Expense> Expenses => Set<Expense>();
    public DbSet<Account> Accounts => Set<Account>();
    public DbSet<JournalEntry> JournalEntries => Set<JournalEntry>();
    public DbSet<JournalEntryLine> JournalEntryLines => Set<JournalEntryLine>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        // Configure Store
        modelBuilder.Entity<Store>(e =>
        {
            e.ToTable("Stores");
            e.HasKey(x => x.Id);
            e.Property(x => x.Code).HasMaxLength(32).IsRequired();
            e.Property(x => x.Name).HasMaxLength(200).IsRequired();
            e.Property(x => x.Slogan).HasMaxLength(200).IsRequired();
            e.Property(x => x.CurrencyCode).HasMaxLength(10).IsRequired();
            e.Property(x => x.CurrencySymbol).HasMaxLength(16).IsRequired();
            e.HasIndex(x => x.Code).IsUnique();
        });

        // Users & Permissions
        modelBuilder.Entity<AppUser>(e =>
        {
            e.ToTable("Users");
            e.HasKey(x => x.Id);
            e.Property(x => x.Username).HasMaxLength(80).IsRequired();
            e.Property(x => x.FullName).HasMaxLength(160).IsRequired();
            e.Property(x => x.PasswordHash).HasMaxLength(256).IsRequired();
            e.Property(x => x.PasswordSalt).HasMaxLength(128).IsRequired();
            e.HasIndex(x => new { x.StoreId, x.Username }).IsUnique();
            e.HasMany(x => x.Permissions)
                .WithOne(p => p.User)
                .HasForeignKey(p => p.UserId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<UserPermission>(e =>
        {
            e.ToTable("UserPermissions");
            e.HasKey(x => x.Id);
            e.Property(x => x.PermissionKey).HasMaxLength(100).IsRequired();
            e.HasIndex(x => new { x.StoreId, x.UserId, x.PermissionKey }).IsUnique();
        });

        modelBuilder.Entity<AuditLog>(e =>
        {
            e.ToTable("AuditLogs");
            e.HasKey(x => x.Id);
            e.Property(x => x.Username).HasMaxLength(80).IsRequired();
            e.Property(x => x.EntityType).HasMaxLength(100).IsRequired();
            e.Property(x => x.Description).HasMaxLength(1000).IsRequired();
            e.Property(x => x.MachineName).HasMaxLength(120).IsRequired();
            e.HasIndex(x => new { x.StoreId, x.TimestampUtc });
        });

        modelBuilder.Entity<AppSetting>(e =>
        {
            e.ToTable("AppSettings");
            e.HasKey(x => x.Id);
            e.Property(x => x.Key).HasMaxLength(120).IsRequired();
            e.HasIndex(x => new { x.StoreId, x.Key }).IsUnique();
        });

        modelBuilder.Entity<DocumentSequence>(e =>
        {
            e.ToTable("DocumentSequences");
            e.HasKey(x => x.Id);
            e.Property(x => x.Prefix).HasMaxLength(20).IsRequired();
            e.HasIndex(x => new { x.StoreId, x.DocumentType }).IsUnique();
        });

        // Catalog
        modelBuilder.Entity<Category>(e =>
        {
            e.ToTable("Categories");
            e.HasKey(x => x.Id);
            e.Property(x => x.Name).HasMaxLength(160).IsRequired();
            e.HasIndex(x => new { x.StoreId, x.Name }).IsUnique().HasFilter("\"IsDeleted\" = 0");
        });

        modelBuilder.Entity<UnitOfMeasure>(e =>
        {
            e.ToTable("Units");
            e.HasKey(x => x.Id);
            e.Property(x => x.Name).HasMaxLength(80).IsRequired();
            e.HasIndex(x => new { x.StoreId, x.Name }).IsUnique().HasFilter("\"IsDeleted\" = 0");
        });

        modelBuilder.Entity<Product>(e =>
        {
            e.ToTable("Products");
            e.HasKey(x => x.Id);
            e.Property(x => x.Name).HasMaxLength(240).IsRequired();
            e.Property(x => x.Code).HasMaxLength(64).IsRequired();
            e.Property(x => x.Barcode).HasMaxLength(80);
            e.HasIndex(x => new { x.StoreId, x.Code }).IsUnique().HasFilter("\"IsDeleted\" = 0");
            e.HasIndex(x => new { x.StoreId, x.Barcode }).IsUnique().HasFilter("\"Barcode\" IS NOT NULL AND \"Barcode\" <> '' AND \"IsDeleted\" = 0");
            e.HasOne(x => x.Category).WithMany().HasForeignKey(x => x.CategoryId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.BaseUnit).WithMany().HasForeignKey(x => x.BaseUnitId).OnDelete(DeleteBehavior.Restrict);
            e.HasMany(x => x.AdditionalUnits).WithOne(u => u.Product).HasForeignKey(u => u.ProductId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany(x => x.Variants).WithOne(v => v.Product).HasForeignKey(v => v.ProductId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany(x => x.PriceHistory).WithOne(h => h.Product).HasForeignKey(h => h.ProductId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<ProductUnit>(e =>
        {
            e.ToTable("ProductUnits");
            e.HasKey(x => x.Id);
            e.HasOne(x => x.Unit).WithMany().HasForeignKey(x => x.UnitId).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => new { x.StoreId, x.ProductId, x.UnitId }).IsUnique().HasFilter("\"IsDeleted\" = 0");
            e.HasIndex(x => new { x.StoreId, x.Barcode }).IsUnique().HasFilter("\"Barcode\" IS NOT NULL AND \"Barcode\" <> '' AND \"IsDeleted\" = 0");
        });

        modelBuilder.Entity<ProductVariant>(e =>
        {
            e.ToTable("ProductVariants");
            e.HasKey(x => x.Id);
            e.Property(x => x.VariantName).HasMaxLength(160).IsRequired();
            e.HasIndex(x => new { x.StoreId, x.Barcode }).IsUnique().HasFilter("\"Barcode\" IS NOT NULL AND \"Barcode\" <> '' AND \"IsDeleted\" = 0");
        });

        modelBuilder.Entity<ProductPriceHistory>(e =>
        {
            e.ToTable("ProductPriceHistories");
            e.HasKey(x => x.Id);
            e.HasIndex(x => new { x.StoreId, x.ProductId, x.ChangedAtUtc });
        });

        // Inventory
        modelBuilder.Entity<StockMovement>(e =>
        {
            e.ToTable("StockMovements");
            e.HasKey(x => x.Id);
            e.Property(x => x.Reason).HasMaxLength(400).IsRequired();
            e.HasOne(x => x.Product).WithMany().HasForeignKey(x => x.ProductId).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => new { x.StoreId, x.ProductId, x.MovementDateUtc });
        });

        modelBuilder.Entity<StockCountSession>(e =>
        {
            e.ToTable("StockCountSessions");
            e.HasKey(x => x.Id);
            e.Property(x => x.SessionNumber).HasMaxLength(40).IsRequired();
            e.HasIndex(x => new { x.StoreId, x.SessionNumber }).IsUnique();
            e.HasMany(x => x.Lines).WithOne(l => l.Session).HasForeignKey(l => l.SessionId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<StockCountLine>(e =>
        {
            e.ToTable("StockCountLines");
            e.HasKey(x => x.Id);
            e.Ignore(x => x.DifferenceQuantity);
            e.Ignore(x => x.DifferenceValue);
            e.HasOne(x => x.Product).WithMany().HasForeignKey(x => x.ProductId).OnDelete(DeleteBehavior.Restrict);
        });

        // Parties
        modelBuilder.Entity<Customer>(e =>
        {
            e.ToTable("Customers");
            e.HasKey(x => x.Id);
            e.Property(x => x.Name).HasMaxLength(200).IsRequired();
            e.HasIndex(x => new { x.StoreId, x.CustomerNumber }).IsUnique();
            e.HasMany(x => x.LedgerEntries).WithOne(l => l.Customer).HasForeignKey(l => l.CustomerId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<CustomerLedgerEntry>(e =>
        {
            e.ToTable("CustomerLedgerEntries");
            e.HasKey(x => x.Id);
            e.HasIndex(x => new { x.StoreId, x.CustomerId, x.TransactionDateUtc });
        });

        modelBuilder.Entity<Supplier>(e =>
        {
            e.ToTable("Suppliers");
            e.HasKey(x => x.Id);
            e.Property(x => x.Name).HasMaxLength(200).IsRequired();
            e.HasIndex(x => new { x.StoreId, x.SupplierNumber }).IsUnique();
            e.HasMany(x => x.LedgerEntries).WithOne(l => l.Supplier).HasForeignKey(l => l.SupplierId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<SupplierLedgerEntry>(e =>
        {
            e.ToTable("SupplierLedgerEntries");
            e.HasKey(x => x.Id);
            e.HasIndex(x => new { x.StoreId, x.SupplierId, x.TransactionDateUtc });
        });

        // Sales & Purchases
        modelBuilder.Entity<SaleInvoice>(e =>
        {
            e.ToTable("SaleInvoices");
            e.HasKey(x => x.Id);
            e.Property(x => x.InvoiceNumber).HasMaxLength(40).IsRequired();
            e.HasIndex(x => new { x.StoreId, x.InvoiceNumber }).IsUnique();
            e.HasIndex(x => new { x.StoreId, x.IdempotencyKey }).IsUnique().HasFilter("\"IdempotencyKey\" IS NOT NULL");
            e.HasIndex(x => new { x.StoreId, x.InvoiceDateUtc });
            e.HasOne(x => x.Customer).WithMany().HasForeignKey(x => x.CustomerId).OnDelete(DeleteBehavior.Restrict);
            e.HasMany(x => x.Items).WithOne(i => i.SaleInvoice).HasForeignKey(i => i.SaleInvoiceId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany(x => x.Returns).WithOne(r => r.SaleInvoice).HasForeignKey(r => r.SaleInvoiceId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<SaleInvoiceItem>(e =>
        {
            e.ToTable("SaleInvoiceItems");
            e.HasKey(x => x.Id);
            e.HasOne(x => x.Product).WithMany().HasForeignKey(x => x.ProductId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<SaleReturn>(e =>
        {
            e.ToTable("SaleReturns");
            e.HasKey(x => x.Id);
            e.Property(x => x.ReturnNumber).HasMaxLength(40).IsRequired();
            e.HasIndex(x => new { x.StoreId, x.ReturnNumber }).IsUnique();
            e.HasMany(x => x.Items).WithOne(i => i.SaleReturn).HasForeignKey(i => i.SaleReturnId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<SaleReturnItem>(e =>
        {
            e.ToTable("SaleReturnItems");
            e.HasKey(x => x.Id);
        });

        modelBuilder.Entity<PurchaseInvoice>(e =>
        {
            e.ToTable("PurchaseInvoices");
            e.HasKey(x => x.Id);
            e.Property(x => x.InvoiceNumber).HasMaxLength(40).IsRequired();
            e.HasIndex(x => new { x.StoreId, x.InvoiceNumber }).IsUnique();
            e.HasIndex(x => new { x.StoreId, x.IdempotencyKey }).IsUnique().HasFilter("\"IdempotencyKey\" IS NOT NULL");
            e.HasIndex(x => new { x.StoreId, x.InvoiceDateUtc });
            e.HasOne(x => x.Supplier).WithMany().HasForeignKey(x => x.SupplierId).OnDelete(DeleteBehavior.Restrict);
            e.HasMany(x => x.Items).WithOne(i => i.PurchaseInvoice).HasForeignKey(i => i.PurchaseInvoiceId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany(x => x.Returns).WithOne(r => r.PurchaseInvoice).HasForeignKey(r => r.PurchaseInvoiceId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<PurchaseInvoiceItem>(e =>
        {
            e.ToTable("PurchaseInvoiceItems");
            e.HasKey(x => x.Id);
            e.HasOne(x => x.Product).WithMany().HasForeignKey(x => x.ProductId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<PurchaseReturn>(e =>
        {
            e.ToTable("PurchaseReturns");
            e.HasKey(x => x.Id);
            e.Property(x => x.ReturnNumber).HasMaxLength(40).IsRequired();
            e.HasIndex(x => new { x.StoreId, x.ReturnNumber }).IsUnique();
            e.HasMany(x => x.Items).WithOne(i => i.PurchaseReturn).HasForeignKey(i => i.PurchaseReturnId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<PurchaseReturnItem>(e =>
        {
            e.ToTable("PurchaseReturnItems");
            e.HasKey(x => x.Id);
        });

        // Finance & Accounting
        modelBuilder.Entity<CashBox>(e =>
        {
            e.ToTable("CashBoxes");
            e.HasKey(x => x.Id);
            e.Property(x => x.Name).HasMaxLength(120).IsRequired();
            e.HasIndex(x => new { x.StoreId, x.Name }).IsUnique().HasFilter("\"IsDeleted\" = 0");
        });

        modelBuilder.Entity<CashTransaction>(e =>
        {
            e.ToTable("CashTransactions");
            e.HasKey(x => x.Id);
            e.Property(x => x.TransactionNumber).HasMaxLength(40).IsRequired();
            e.HasIndex(x => new { x.StoreId, x.TransactionNumber }).IsUnique();
            e.HasIndex(x => new { x.StoreId, x.IdempotencyKey }).IsUnique().HasFilter("\"IdempotencyKey\" IS NOT NULL");
            e.HasIndex(x => new { x.StoreId, x.TransactionDateUtc });
            e.HasOne(x => x.CashBox).WithMany().HasForeignKey(x => x.CashBoxId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<DailyCashClose>(e =>
        {
            e.ToTable("DailyCashCloses");
            e.HasKey(x => x.Id);
            e.HasIndex(x => new { x.StoreId, x.BusinessDateUtc });
            e.HasOne(x => x.CashBox).WithMany().HasForeignKey(x => x.CashBoxId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<ExpenseCategory>(e =>
        {
            e.ToTable("ExpenseCategories");
            e.HasKey(x => x.Id);
            e.Property(x => x.Name).HasMaxLength(120).IsRequired();
            e.HasIndex(x => new { x.StoreId, x.Name }).IsUnique().HasFilter("\"IsDeleted\" = 0");
        });

        modelBuilder.Entity<Expense>(e =>
        {
            e.ToTable("Expenses");
            e.HasKey(x => x.Id);
            e.Property(x => x.ExpenseNumber).HasMaxLength(40).IsRequired();
            e.HasIndex(x => new { x.StoreId, x.ExpenseNumber }).IsUnique();
            e.HasIndex(x => new { x.StoreId, x.IdempotencyKey }).IsUnique().HasFilter("\"IdempotencyKey\" IS NOT NULL");
            e.HasIndex(x => new { x.StoreId, x.ExpenseDateUtc });
            e.HasOne(x => x.Category).WithMany().HasForeignKey(x => x.ExpenseCategoryId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<Account>(e =>
        {
            e.ToTable("Accounts");
            e.HasKey(x => x.Id);
            e.Property(x => x.Code).HasMaxLength(24).IsRequired();
            e.Property(x => x.Name).HasMaxLength(160).IsRequired();
            e.HasIndex(x => new { x.StoreId, x.Code }).IsUnique();
        });

        modelBuilder.Entity<JournalEntry>(e =>
        {
            e.ToTable("JournalEntries");
            e.HasKey(x => x.Id);
            e.Property(x => x.EntryNumber).HasMaxLength(40).IsRequired();
            e.HasIndex(x => new { x.StoreId, x.EntryNumber }).IsUnique();
            e.HasIndex(x => new { x.StoreId, x.EntryDateUtc });
            e.HasMany(x => x.Lines).WithOne(l => l.JournalEntry).HasForeignKey(l => l.JournalEntryId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<JournalEntryLine>(e =>
        {
            e.ToTable("JournalEntryLines");
            e.HasKey(x => x.Id);
            e.HasOne(x => x.Account).WithMany().HasForeignKey(x => x.AccountId).OnDelete(DeleteBehavior.Restrict);
        });

        // Explicitly apply decimal precision metadata across every decimal property.
        // Note: EF Core SQLite stores decimals as exact TEXT to avoid IEEE-754 rounding errors.
        foreach (var entityType in modelBuilder.Model.GetEntityTypes())
        {
            foreach (var property in entityType.GetProperties())
            {
                if (property.ClrType == typeof(decimal) || property.ClrType == typeof(decimal?))
                {
                    property.SetPrecision(18);
                    property.SetScale(4);
                }
            }
        }
    }

    public override int SaveChanges()
    {
        TouchUpdatedTimestamps();
        return base.SaveChanges();
    }

    public override Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        TouchUpdatedTimestamps();
        return base.SaveChangesAsync(cancellationToken);
    }

    private void TouchUpdatedTimestamps()
    {
        var now = DateTime.UtcNow;
        foreach (var entry in ChangeTracker.Entries<BaseEntity>())
        {
            if (entry.State == EntityState.Modified)
            {
                entry.Entity.UpdatedAtUtc = now;
            }
            else if (entry.State == EntityState.Added && entry.Entity.CreatedAtUtc == default)
            {
                entry.Entity.CreatedAtUtc = now;
            }
        }
    }
}
