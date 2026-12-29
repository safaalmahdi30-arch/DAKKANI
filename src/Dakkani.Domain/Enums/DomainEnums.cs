namespace Dakkani.Domain.Enums;

public enum UserRole
{
    Admin = 1,
    Cashier = 2,
    InventoryManager = 3,
    Accountant = 4
}

public enum PaymentMethod
{
    Cash = 1,
    Credit = 2,
    Partial = 3
}

public enum InvoiceStatus
{
    Draft = 0,
    Posted = 1,
    PartiallyReturned = 2,
    Returned = 3,
    Voided = 4
}

public enum StockMovementType
{
    OpeningBalance = 1,
    PurchaseIn = 2,
    SaleOut = 3,
    SaleReturnIn = 4,
    PurchaseReturnOut = 5,
    AdjustmentIn = 6,
    AdjustmentOut = 7,
    DamagedOrLost = 8,
    InventoryCountAdjustment = 9,
    ManualIn = 10,
    ManualOut = 11
}

public enum CashTransactionType
{
    OpeningBalance = 1,
    CashSale = 2,
    CustomerDebtCollection = 3,
    OtherReceipt = 4,
    CashPurchase = 5,
    SupplierPayment = 6,
    ExpensePayment = 7,
    SaleReturnRefund = 8,
    PurchaseReturnReceipt = 9,
    OtherPayment = 10,
    CapitalDeposit = 11,
    CapitalWithdrawal = 12,
    DailyCloseVariance = 13
}

public enum CashDirection
{
    In = 1,
    Out = 2
}

public enum LedgerAccountType
{
    Asset = 1,
    Liability = 2,
    Equity = 3,
    Revenue = 4,
    CostOfGoodsSold = 5,
    Expense = 6
}

public enum PartyTransactionType
{
    OpeningBalance = 1,
    Invoice = 2,
    Payment = 3,
    Return = 4,
    Adjustment = 5
}

public enum ThemeMode
{
    Light = 0,
    Dark = 1
}

public enum AuditAction
{
    Create = 1,
    Update = 2,
    Delete = 3,
    Login = 4,
    Logout = 5,
    LoginFailed = 6,
    Lock = 7,
    Unlock = 8,
    PasswordChange = 9,
    PostInvoice = 10,
    VoidInvoice = 11,
    ReturnInvoice = 12,
    PriceChange = 13,
    StockAdjustment = 14,
    Backup = 15,
    Restore = 16,
    DailyClose = 17,
    SettingsChange = 18,
    PermissionChange = 19,
    StoreCreate = 20,
    StoreSwitch = 21
}

public enum StockCountStatus
{
    Open = 0,
    Completed = 1,
    Cancelled = 2
}

public enum DocumentType
{
    SaleInvoice = 1,
    SaleReturn = 2,
    PurchaseInvoice = 3,
    PurchaseReturn = 4,
    Expense = 5,
    CashTransaction = 6,
    StockCount = 7,
    JournalEntry = 8,
    CustomerReceipt = 9,
    SupplierPayment = 10
}
