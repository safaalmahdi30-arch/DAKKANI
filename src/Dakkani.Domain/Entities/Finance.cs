using Dakkani.Domain.Common;
using Dakkani.Domain.Enums;

namespace Dakkani.Domain.Entities;

public class CashBox : StoreScopedEntity
{
    public string Name { get; set; } = "الصندوق الرئيسي";
    public decimal OpeningBalance { get; set; }
    public decimal CurrentBalance { get; set; }
    public bool IsDefault { get; set; } = true;
    public bool IsActive { get; set; } = true;
}

public class CashTransaction : StoreScopedEntity
{
    public string TransactionNumber { get; set; } = string.Empty;
    public Guid CashBoxId { get; set; }
    public CashBox? CashBox { get; set; }
    public CashTransactionType TransactionType { get; set; }
    public CashDirection Direction { get; set; }
    public decimal Amount { get; set; }
    public decimal BalanceAfter { get; set; }
    public DateTime TransactionDateUtc { get; set; } = DateTime.UtcNow;
    public string? ReferenceType { get; set; }
    public Guid? ReferenceId { get; set; }
    public string? ReferenceNumber { get; set; }
    public string Description { get; set; } = string.Empty;
    public string? IdempotencyKey { get; set; }
    public Guid? UserId { get; set; }
    public string Username { get; set; } = string.Empty;
}

public class DailyCashClose : StoreScopedEntity
{
    public Guid CashBoxId { get; set; }
    public CashBox? CashBox { get; set; }
    public DateTime BusinessDateUtc { get; set; }
    public DateTime ClosedAtUtc { get; set; } = DateTime.UtcNow;
    public decimal ExpectedBalance { get; set; }
    public decimal ActualCountedBalance { get; set; }
    public decimal VarianceAmount { get; set; } // Actual - Expected
    public decimal TotalReceipts { get; set; }
    public decimal TotalPayments { get; set; }
    public string? Notes { get; set; }
    public Guid? ClosedByUserId { get; set; }
    public string ClosedByUsername { get; set; } = string.Empty;
}

public class ExpenseCategory : StoreScopedEntity
{
    public string Name { get; set; } = string.Empty;
    public bool IsSystemDefault { get; set; }
    public bool IsActive { get; set; } = true;
}

public class Expense : StoreScopedEntity
{
    public string ExpenseNumber { get; set; } = string.Empty;
    public Guid ExpenseCategoryId { get; set; }
    public ExpenseCategory? Category { get; set; }
    public decimal Amount { get; set; }
    public DateTime ExpenseDateUtc { get; set; } = DateTime.UtcNow;
    public PaymentMethod PaymentMethod { get; set; } = PaymentMethod.Cash;
    public Guid? CashBoxId { get; set; }
    public string Description { get; set; } = string.Empty;
    public string? Notes { get; set; }
    public string? IdempotencyKey { get; set; }
    public Guid? UserId { get; set; }
    public string Username { get; set; } = string.Empty;
}

public class Account : StoreScopedEntity
{
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public LedgerAccountType AccountType { get; set; }
    public bool IsSystemAccount { get; set; }
    public bool IsActive { get; set; } = true;
}

public class JournalEntry : StoreScopedEntity
{
    public string EntryNumber { get; set; } = string.Empty;
    public DateTime EntryDateUtc { get; set; } = DateTime.UtcNow;
    public string Description { get; set; } = string.Empty;
    public string? ReferenceType { get; set; }
    public Guid? ReferenceId { get; set; }
    public string? ReferenceNumber { get; set; }
    public bool IsReversal { get; set; }
    public Guid? ReversedEntryId { get; set; }
    public Guid? UserId { get; set; }
    public string Username { get; set; } = string.Empty;

    public ICollection<JournalEntryLine> Lines { get; set; } = new List<JournalEntryLine>();
}

public class JournalEntryLine : StoreScopedEntity
{
    public Guid JournalEntryId { get; set; }
    public JournalEntry? JournalEntry { get; set; }
    public Guid AccountId { get; set; }
    public Account? Account { get; set; }
    public decimal Debit { get; set; }
    public decimal Credit { get; set; }
    public string? Memo { get; set; }
}
