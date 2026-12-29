using Dakkani.Domain.Common;
using Dakkani.Domain.Enums;

namespace Dakkani.Domain.Entities;

public class SaleInvoice : StoreScopedEntity
{
    public string InvoiceNumber { get; set; } = string.Empty;
    public DateTime InvoiceDateUtc { get; set; } = DateTime.UtcNow;
    public Guid? CustomerId { get; set; }
    public Customer? Customer { get; set; }
    public string CustomerNameSnapshot { get; set; } = "زبون نقدي";

    public PaymentMethod PaymentMethod { get; set; } = PaymentMethod.Cash;
    public InvoiceStatus Status { get; set; } = InvoiceStatus.Posted;

    public decimal Subtotal { get; set; }
    public decimal DiscountAmount { get; set; }
    public decimal TaxAmount { get; set; }
    public decimal NetTotal { get; set; }
    public decimal PaidAmount { get; set; }
    public decimal RemainingAmount { get; set; }
    public decimal TotalCostOfGoodsSold { get; set; }

    public string? Notes { get; set; }
    public string? IdempotencyKey { get; set; }
    public Guid? UserId { get; set; }
    public string Username { get; set; } = string.Empty;
    public DateTime? VoidedAtUtc { get; set; }
    public string? VoidReason { get; set; }

    public ICollection<SaleInvoiceItem> Items { get; set; } = new List<SaleInvoiceItem>();
    public ICollection<SaleReturn> Returns { get; set; } = new List<SaleReturn>();
}

public class SaleInvoiceItem : StoreScopedEntity
{
    public Guid SaleInvoiceId { get; set; }
    public SaleInvoice? SaleInvoice { get; set; }
    public Guid ProductId { get; set; }
    public Product? Product { get; set; }
    public Guid? VariantId { get; set; }
    public string ProductNameSnapshot { get; set; } = string.Empty;
    public Guid UnitId { get; set; }
    public string UnitNameSnapshot { get; set; } = string.Empty;
    public decimal ConversionFactorToBase { get; set; } = 1m;
    public decimal Quantity { get; set; }
    public decimal BaseQuantity { get; set; }
    public decimal ReturnedBaseQuantity { get; set; }
    public decimal UnitPrice { get; set; }
    public decimal DiscountAmount { get; set; }
    public decimal LineTotal { get; set; }
    /// <summary>
    /// Moving weighted average cost per base unit captured at the time of sale.
    /// </summary>
    public decimal UnitCostBaseSnapshot { get; set; }
    public decimal TotalCostSnapshot { get; set; }
}

public class SaleReturn : StoreScopedEntity
{
    public string ReturnNumber { get; set; } = string.Empty;
    public Guid SaleInvoiceId { get; set; }
    public SaleInvoice? SaleInvoice { get; set; }
    public Guid? CustomerId { get; set; }
    public DateTime ReturnDateUtc { get; set; } = DateTime.UtcNow;
    public decimal TotalReturnAmount { get; set; }
    public decimal CashRefundedAmount { get; set; }
    public decimal DebtCreditedAmount { get; set; }
    public decimal TotalCostReversed { get; set; }
    public string? Reason { get; set; }
    public Guid? UserId { get; set; }
    public string Username { get; set; } = string.Empty;

    public ICollection<SaleReturnItem> Items { get; set; } = new List<SaleReturnItem>();
}

public class SaleReturnItem : StoreScopedEntity
{
    public Guid SaleReturnId { get; set; }
    public SaleReturn? SaleReturn { get; set; }
    public Guid SaleInvoiceItemId { get; set; }
    public Guid ProductId { get; set; }
    public Guid? VariantId { get; set; }
    public decimal Quantity { get; set; }
    public decimal BaseQuantity { get; set; }
    public decimal UnitPrice { get; set; }
    public decimal LineTotal { get; set; }
    public decimal UnitCostBaseReversed { get; set; }
}

public class PurchaseInvoice : StoreScopedEntity
{
    public string InvoiceNumber { get; set; } = string.Empty;
    public string? SupplierInvoiceNumber { get; set; }
    public DateTime InvoiceDateUtc { get; set; } = DateTime.UtcNow;
    public Guid? SupplierId { get; set; }
    public Supplier? Supplier { get; set; }
    public string SupplierNameSnapshot { get; set; } = "مورد نقدي";

    public PaymentMethod PaymentMethod { get; set; } = PaymentMethod.Cash;
    public InvoiceStatus Status { get; set; } = InvoiceStatus.Posted;

    public decimal Subtotal { get; set; }
    public decimal DiscountAmount { get; set; }
    public decimal NetTotal { get; set; }
    public decimal PaidAmount { get; set; }
    public decimal RemainingAmount { get; set; }

    public string? Notes { get; set; }
    public string? IdempotencyKey { get; set; }
    public Guid? UserId { get; set; }
    public string Username { get; set; } = string.Empty;
    public DateTime? VoidedAtUtc { get; set; }
    public string? VoidReason { get; set; }

    public ICollection<PurchaseInvoiceItem> Items { get; set; } = new List<PurchaseInvoiceItem>();
    public ICollection<PurchaseReturn> Returns { get; set; } = new List<PurchaseReturn>();
}

public class PurchaseInvoiceItem : StoreScopedEntity
{
    public Guid PurchaseInvoiceId { get; set; }
    public PurchaseInvoice? PurchaseInvoice { get; set; }
    public Guid ProductId { get; set; }
    public Product? Product { get; set; }
    public Guid? VariantId { get; set; }
    public string ProductNameSnapshot { get; set; } = string.Empty;
    public Guid UnitId { get; set; }
    public string UnitNameSnapshot { get; set; } = string.Empty;
    public decimal ConversionFactorToBase { get; set; } = 1m;
    public decimal Quantity { get; set; }
    public decimal BaseQuantity { get; set; }
    public decimal ReturnedBaseQuantity { get; set; }
    public decimal UnitPurchasePrice { get; set; }
    public decimal DiscountAmount { get; set; }
    public decimal LineTotal { get; set; }
    public decimal EffectiveUnitCostBase { get; set; }
}

public class PurchaseReturn : StoreScopedEntity
{
    public string ReturnNumber { get; set; } = string.Empty;
    public Guid PurchaseInvoiceId { get; set; }
    public PurchaseInvoice? PurchaseInvoice { get; set; }
    public Guid? SupplierId { get; set; }
    public DateTime ReturnDateUtc { get; set; } = DateTime.UtcNow;
    public decimal TotalReturnAmount { get; set; }
    public decimal CashReceivedAmount { get; set; }
    public decimal PayableReducedAmount { get; set; }
    public string? Reason { get; set; }
    public Guid? UserId { get; set; }
    public string Username { get; set; } = string.Empty;

    public ICollection<PurchaseReturnItem> Items { get; set; } = new List<PurchaseReturnItem>();
}

public class PurchaseReturnItem : StoreScopedEntity
{
    public Guid PurchaseReturnId { get; set; }
    public PurchaseReturn? PurchaseReturn { get; set; }
    public Guid PurchaseInvoiceItemId { get; set; }
    public Guid ProductId { get; set; }
    public Guid? VariantId { get; set; }
    public decimal Quantity { get; set; }
    public decimal BaseQuantity { get; set; }
    public decimal UnitCost { get; set; }
    public decimal LineTotal { get; set; }
}
