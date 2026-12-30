using Dakkani.Application.Common;
using Dakkani.Domain.Entities;
using Dakkani.Domain.Enums;

namespace Dakkani.Application.Abstractions;

// ===== Customers & Suppliers DTOs =====

public sealed record PartyCreateRequest(
    Guid StoreId,
    string Name,
    string? Phone = null,
    string? Address = null,
    decimal OpeningBalance = 0m,
    decimal? CreditLimit = null,
    string? Notes = null);

public sealed record PartyUpdateRequest(
    Guid StoreId,
    Guid PartyId,
    string Name,
    string? Phone = null,
    string? Address = null,
    decimal? CreditLimit = null,
    string? Notes = null,
    bool IsActive = true);

public sealed record PartyPaymentRequest(
    Guid StoreId,
    Guid PartyId,
    decimal Amount,
    Guid? CashBoxId = null,
    string? Notes = null,
    string? IdempotencyKey = null);

public sealed record PartyStatementItem(
    DateTime DateUtc,
    string TransactionTypeArabic,
    string? ReferenceNumber,
    string Description,
    decimal Debit,
    decimal Credit,
    decimal BalanceAfter,
    string Username);

// ===== Sales / POS DTOs =====

public sealed record SaleLineInput(
    Guid ProductId,
    Guid? UnitId,
    decimal Quantity,
    decimal UnitPrice,
    decimal DiscountAmount = 0m,
    Guid? VariantId = null);

public sealed record SaleCreateRequest(
    Guid StoreId,
    Guid? CustomerId,
    PaymentMethod PaymentMethod,
    decimal DiscountAmount,
    decimal PaidAmount,
    IReadOnlyList<SaleLineInput> Items,
    string? Notes = null,
    Guid? CashBoxId = null,
    string? IdempotencyKey = null);

public sealed record SaleReturnLineInput(
    Guid SaleInvoiceItemId,
    decimal QuantityToReturn);

public sealed record SaleReturnRequest(
    Guid StoreId,
    Guid SaleInvoiceId,
    IReadOnlyList<SaleReturnLineInput> Items,
    bool RefundAsCash,
    string? Reason = null,
    Guid? CashBoxId = null);

public sealed record SaleInvoiceListItem(
    Guid Id,
    string InvoiceNumber,
    DateTime InvoiceDateUtc,
    string CustomerName,
    string PaymentMethodArabic,
    string StatusArabic,
    InvoiceStatus Status,
    decimal NetTotal,
    decimal PaidAmount,
    decimal RemainingAmount,
    decimal Cogs,
    string Username);

// ===== Purchases DTOs =====

public sealed record PurchaseLineInput(
    Guid ProductId,
    Guid? UnitId,
    decimal Quantity,
    decimal UnitPurchasePrice,
    decimal DiscountAmount = 0m,
    Guid? VariantId = null);

public sealed record PurchaseCreateRequest(
    Guid StoreId,
    Guid? SupplierId,
    string? SupplierInvoiceNumber,
    PaymentMethod PaymentMethod,
    decimal DiscountAmount,
    decimal PaidAmount,
    IReadOnlyList<PurchaseLineInput> Items,
    string? Notes = null,
    Guid? CashBoxId = null,
    string? IdempotencyKey = null);

public sealed record PurchaseReturnLineInput(
    Guid PurchaseInvoiceItemId,
    decimal QuantityToReturn);

public sealed record PurchaseReturnRequest(
    Guid StoreId,
    Guid PurchaseInvoiceId,
    IReadOnlyList<PurchaseReturnLineInput> Items,
    bool ReceiveAsCash,
    string? Reason = null,
    Guid? CashBoxId = null);

public sealed record PurchaseInvoiceListItem(
    Guid Id,
    string InvoiceNumber,
    string? SupplierInvoiceNumber,
    DateTime InvoiceDateUtc,
    string SupplierName,
    string PaymentMethodArabic,
    string StatusArabic,
    InvoiceStatus Status,
    decimal NetTotal,
    decimal PaidAmount,
    decimal RemainingAmount,
    string Username);

// ===== Cashbox & Expenses DTOs =====

public sealed record CashboxManualEntryRequest(
    Guid StoreId,
    Guid? CashBoxId,
    CashTransactionType TransactionType,
    decimal Amount,
    string Description,
    string? ReferenceNumber = null,
    string? IdempotencyKey = null);

public sealed record CashboxSummary(
    Guid CashBoxId,
    string CashBoxName,
    decimal OpeningBalance,
    decimal TotalReceipts,
    decimal TotalPayments,
    decimal CurrentBalance,
    IReadOnlyList<CashTransactionListItem> RecentTransactions);

public sealed record CashTransactionListItem(
    Guid Id,
    string TransactionNumber,
    DateTime TransactionDateUtc,
    string TypeArabic,
    string DirectionArabic,
    decimal Amount,
    decimal BalanceAfter,
    string Description,
    string? ReferenceNumber,
    string Username);

public sealed record DailyCloseRequest(
    Guid StoreId,
    Guid? CashBoxId,
    decimal ActualCountedBalance,
    string? Notes = null);

public sealed record ExpenseCreateRequest(
    Guid StoreId,
    Guid ExpenseCategoryId,
    decimal Amount,
    PaymentMethod PaymentMethod,
    string Description,
    string? Notes = null,
    Guid? CashBoxId = null,
    string? IdempotencyKey = null);

public sealed record ExpenseListItem(
    Guid Id,
    string ExpenseNumber,
    DateTime ExpenseDateUtc,
    string CategoryName,
    decimal Amount,
    string PaymentMethodArabic,
    string Description,
    string Username);

// ===== Accounting DTOs =====

public sealed record ProfitAndLossSummary(
    DateTime FromUtc,
    DateTime ToUtc,
    decimal GrossSales,
    decimal SalesReturns,
    decimal NetSales,
    decimal CostOfGoodsSold,
    decimal GrossProfit,
    decimal OperatingExpenses,
    decimal NetProfit,
    decimal CashboxBalance,
    decimal InventoryValue,
    decimal TotalCustomerDebts,
    decimal TotalSupplierPayables);

public sealed record AccountBalanceItem(
    Guid AccountId,
    string Code,
    string Name,
    LedgerAccountType AccountType,
    string AccountTypeArabic,
    decimal TotalDebit,
    decimal TotalCredit,
    decimal NetBalance);

public sealed record JournalEntryListItem(
    Guid Id,
    string EntryNumber,
    DateTime EntryDateUtc,
    string Description,
    string? ReferenceNumber,
    bool IsReversal,
    decimal TotalDebit,
    decimal TotalCredit,
    string Username);

// ===== Reports DTOs =====

public enum ReportKind
{
    DailySales = 1,
    WeeklySales = 2,
    MonthlySales = 3,
    YearlySales = 4,
    ProfitAndLoss = 5,
    CashVsCreditSales = 6,
    Purchases = 7,
    Expenses = 8,
    CashboxMovements = 9,
    InventoryAndCount = 10,
    CustomerDebts = 11,
    SupplierPayables = 12,
    TopSellingProducts = 13,
    StagnantProducts = 14,
    Returns = 15
}

public sealed record ReportTableResult(
    string Title,
    string SummaryLine,
    IReadOnlyList<string> Columns,
    IReadOnlyList<IReadOnlyList<string>> Rows);

// ===== Service Interfaces =====

public interface ICustomerService
{
    Task<IReadOnlyList<Customer>> GetAllAsync(Guid storeId, string? search = null, CancellationToken cancellationToken = default);
    Task<Customer?> GetByIdAsync(Guid storeId, Guid customerId, CancellationToken cancellationToken = default);
    Task<ServiceResult<Customer>> CreateAsync(PartyCreateRequest request, CancellationToken cancellationToken = default);
    Task<ServiceResult<Customer>> UpdateAsync(PartyUpdateRequest request, CancellationToken cancellationToken = default);
    Task<ServiceResult<CashTransaction>> CollectDebtAsync(PartyPaymentRequest request, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<PartyStatementItem>> GetStatementAsync(Guid storeId, Guid customerId, CancellationToken cancellationToken = default);
}

public interface ISupplierService
{
    Task<IReadOnlyList<Supplier>> GetAllAsync(Guid storeId, string? search = null, CancellationToken cancellationToken = default);
    Task<Supplier?> GetByIdAsync(Guid storeId, Guid supplierId, CancellationToken cancellationToken = default);
    Task<ServiceResult<Supplier>> CreateAsync(PartyCreateRequest request, CancellationToken cancellationToken = default);
    Task<ServiceResult<Supplier>> UpdateAsync(PartyUpdateRequest request, CancellationToken cancellationToken = default);
    Task<ServiceResult<CashTransaction>> PaySupplierAsync(PartyPaymentRequest request, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<PartyStatementItem>> GetStatementAsync(Guid storeId, Guid supplierId, CancellationToken cancellationToken = default);
}

public interface ISalesService
{
    Task<ServiceResult<SaleInvoice>> PostSaleAsync(SaleCreateRequest request, CancellationToken cancellationToken = default);
    Task<ServiceResult<SaleReturn>> ReturnSaleAsync(SaleReturnRequest request, CancellationToken cancellationToken = default);
    Task<ServiceResult> VoidSaleAsync(Guid storeId, Guid saleInvoiceId, string reason, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<SaleInvoiceListItem>> GetInvoicesAsync(Guid storeId, DateTime? fromUtc = null, DateTime? toUtc = null, CancellationToken cancellationToken = default);
    Task<SaleInvoice?> GetInvoiceDetailAsync(Guid storeId, Guid invoiceId, CancellationToken cancellationToken = default);
}

public interface IPurchaseService
{
    Task<ServiceResult<PurchaseInvoice>> PostPurchaseAsync(PurchaseCreateRequest request, CancellationToken cancellationToken = default);
    Task<ServiceResult<PurchaseReturn>> ReturnPurchaseAsync(PurchaseReturnRequest request, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<PurchaseInvoiceListItem>> GetInvoicesAsync(Guid storeId, DateTime? fromUtc = null, DateTime? toUtc = null, CancellationToken cancellationToken = default);
    Task<PurchaseInvoice?> GetInvoiceDetailAsync(Guid storeId, Guid invoiceId, CancellationToken cancellationToken = default);
}

public interface ICashboxService
{
    Task<CashboxSummary> GetSummaryAsync(Guid storeId, Guid? cashBoxId = null, CancellationToken cancellationToken = default);
    Task<ServiceResult<CashTransaction>> RecordManualEntryAsync(CashboxManualEntryRequest request, CancellationToken cancellationToken = default);
    Task<ServiceResult<DailyCashClose>> CloseDayAsync(DailyCloseRequest request, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<DailyCashClose>> GetDailyClosesAsync(Guid storeId, CancellationToken cancellationToken = default);
}

public interface IExpenseService
{
    Task<IReadOnlyList<ExpenseCategory>> GetCategoriesAsync(Guid storeId, CancellationToken cancellationToken = default);
    Task<ServiceResult<ExpenseCategory>> CreateCategoryAsync(Guid storeId, string name, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<ExpenseListItem>> GetExpensesAsync(Guid storeId, DateTime? fromUtc = null, DateTime? toUtc = null, CancellationToken cancellationToken = default);
    Task<ServiceResult<Expense>> CreateExpenseAsync(ExpenseCreateRequest request, CancellationToken cancellationToken = default);
}

public interface IAccountingService
{
    Task<ProfitAndLossSummary> GetProfitAndLossAsync(Guid storeId, DateTime fromUtc, DateTime toUtc, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<AccountBalanceItem>> GetTrialBalanceAsync(Guid storeId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<JournalEntryListItem>> GetJournalEntriesAsync(Guid storeId, int maxCount = 200, CancellationToken cancellationToken = default);
}

public interface IReportingService
{
    Task<ReportTableResult> GenerateReportAsync(Guid storeId, ReportKind kind, DateTime fromUtc, DateTime toUtc, CancellationToken cancellationToken = default);
    Task<ServiceResult<string>> ExportReportToCsvAsync(ReportTableResult report, string filePath, CancellationToken cancellationToken = default);
    Task<ServiceResult<string>> ExportReportToHtmlAsync(ReportTableResult report, Store store, string filePath, CancellationToken cancellationToken = default);
}
