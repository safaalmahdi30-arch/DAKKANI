using Dakkani.Domain.Common;
using Dakkani.Domain.Enums;

namespace Dakkani.Domain.Entities;

public class Customer : StoreScopedEntity
{
    public int CustomerNumber { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? Phone { get; set; }
    public string? Address { get; set; }
    public decimal OpeningBalance { get; set; }
    public decimal TotalPurchases { get; set; }
    public decimal TotalPayments { get; set; }
    public decimal CurrentBalance { get; set; } // Positive = customer owes the store
    public decimal? CreditLimit { get; set; }
    public string? Notes { get; set; }
    public bool IsActive { get; set; } = true;

    public ICollection<CustomerLedgerEntry> LedgerEntries { get; set; } = new List<CustomerLedgerEntry>();
}

public class CustomerLedgerEntry : StoreScopedEntity
{
    public Guid CustomerId { get; set; }
    public Customer? Customer { get; set; }
    public PartyTransactionType TransactionType { get; set; }
    public DateTime TransactionDateUtc { get; set; } = DateTime.UtcNow;
    public decimal Debit { get; set; }  // Increases customer debt
    public decimal Credit { get; set; } // Decreases customer debt (payment / return)
    public decimal BalanceAfter { get; set; }
    public string? ReferenceType { get; set; }
    public Guid? ReferenceId { get; set; }
    public string? ReferenceNumber { get; set; }
    public string Description { get; set; } = string.Empty;
    public Guid? UserId { get; set; }
    public string Username { get; set; } = string.Empty;
}

public class Supplier : StoreScopedEntity
{
    public int SupplierNumber { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? Phone { get; set; }
    public string? Address { get; set; }
    public decimal OpeningBalance { get; set; }
    public decimal TotalPurchases { get; set; }
    public decimal TotalPayments { get; set; }
    public decimal CurrentBalance { get; set; } // Positive = store owes supplier
    public string? Notes { get; set; }
    public bool IsActive { get; set; } = true;

    public ICollection<SupplierLedgerEntry> LedgerEntries { get; set; } = new List<SupplierLedgerEntry>();
}

public class SupplierLedgerEntry : StoreScopedEntity
{
    public Guid SupplierId { get; set; }
    public Supplier? Supplier { get; set; }
    public PartyTransactionType TransactionType { get; set; }
    public DateTime TransactionDateUtc { get; set; } = DateTime.UtcNow;
    public decimal Credit { get; set; } // Increases payable to supplier
    public decimal Debit { get; set; }  // Decreases payable (payment / return)
    public decimal BalanceAfter { get; set; }
    public string? ReferenceType { get; set; }
    public Guid? ReferenceId { get; set; }
    public string? ReferenceNumber { get; set; }
    public string Description { get; set; } = string.Empty;
    public Guid? UserId { get; set; }
    public string Username { get; set; } = string.Empty;
}
