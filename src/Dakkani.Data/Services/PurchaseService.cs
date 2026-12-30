using Dakkani.Application.Abstractions;
using Dakkani.Application.Common;
using Dakkani.Domain.Accounting;
using Dakkani.Domain.Common;
using Dakkani.Domain.Entities;
using Dakkani.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace Dakkani.Data.Services;

public sealed class PurchaseService : IPurchaseService
{
    private readonly IDbContextFactory<DakkaniDbContext> _dbFactory;
    private readonly ISequenceGenerator _sequenceGenerator;
    private readonly IAuditService _auditService;
    private readonly ICurrentSession _session;

    public PurchaseService(
        IDbContextFactory<DakkaniDbContext> dbFactory,
        ISequenceGenerator sequenceGenerator,
        IAuditService auditService,
        ICurrentSession session)
    {
        _dbFactory = dbFactory;
        _sequenceGenerator = sequenceGenerator;
        _auditService = auditService;
        _session = session;
    }

    /// <summary>
    /// Posts a purchase invoice updating inventory quantities, moving weighted average cost,
    /// cashbox/supplier payable, and double-entry ledger (Dr Inventory / Cr Cash & AP).
    /// STRICT RULE: Buying merchandise is an ASSET (Inventory), NEVER an immediate operating expense!
    /// </summary>
    public async Task<ServiceResult<PurchaseInvoice>> PostPurchaseAsync(PurchaseCreateRequest request, CancellationToken cancellationToken = default)
    {
        if (request.Items is null || request.Items.Count == 0)
            return ServiceResult<PurchaseInvoice>.Failure("يجب إضافة صنف واحد على الأقل لفاتورة الشراء.");
        if (request.DiscountAmount < 0m)
            return ServiceResult<PurchaseInvoice>.Failure("الخصم لا يمكن أن يكون سالباً.");

        await using var db = await _dbFactory.CreateDbContextAsync(cancellationToken);

        if (!string.IsNullOrWhiteSpace(request.IdempotencyKey))
        {
            var existing = await db.PurchaseInvoices.AsNoTracking().Include(x => x.Items)
                .FirstOrDefaultAsync(x => x.StoreId == request.StoreId && x.IdempotencyKey == request.IdempotencyKey, cancellationToken);
            if (existing is not null) return ServiceResult<PurchaseInvoice>.Success(existing);
        }

        await using var tx = await db.Database.BeginTransactionAsync(cancellationToken);

        Supplier? supplier = null;
        if (request.SupplierId.HasValue)
        {
            supplier = await db.Suppliers.FirstOrDefaultAsync(x => x.StoreId == request.StoreId && x.Id == request.SupplierId.Value && !x.IsDeleted, cancellationToken);
            if (supplier is null)
                return ServiceResult<PurchaseInvoice>.Failure("المورد المحدد غير موجود.");
        }

        var invNo = await SequenceGenerator.NextNumberInContextAsync(db, request.StoreId, DocumentType.PurchaseInvoice, cancellationToken);
        var jrnNo = await SequenceGenerator.NextNumberInContextAsync(db, request.StoreId, DocumentType.JournalEntry, cancellationToken);

        var invoice = new PurchaseInvoice
        {
            StoreId = request.StoreId,
            InvoiceNumber = invNo,
            SupplierInvoiceNumber = request.SupplierInvoiceNumber?.Trim(),
            InvoiceDateUtc = DateTime.UtcNow,
            SupplierId = supplier?.Id,
            SupplierNameSnapshot = supplier?.Name ?? "مورد نقدي",
            PaymentMethod = request.PaymentMethod,
            Status = InvoiceStatus.Posted,
            Notes = request.Notes?.Trim(),
            IdempotencyKey = request.IdempotencyKey,
            UserId = _session.CurrentUserId,
            Username = _session.CurrentUsername
        };

        decimal subtotal = 0m;
        var prepared = new List<(Product Product, Guid UnitId, string UnitName, decimal Factor, decimal Qty, decimal BaseQty, decimal UnitPrice, decimal Discount, decimal LineNet, Guid? VariantId)>();

        foreach (var line in request.Items)
        {
            if (line.Quantity <= 0m) return ServiceResult<PurchaseInvoice>.Failure("الكمية يجب أن تكون أكبر من صفر.");
            if (line.UnitPurchasePrice < 0m || line.DiscountAmount < 0m)
                return ServiceResult<PurchaseInvoice>.Failure("الأسعار والخصومات لا يمكن أن تكون سالبة.");

            var product = await db.Products
                .Include(p => p.BaseUnit)
                .Include(p => p.AdditionalUnits.Where(u => !u.IsDeleted)).ThenInclude(u => u.Unit)
                .FirstOrDefaultAsync(p => p.StoreId == request.StoreId && p.Id == line.ProductId && !p.IsDeleted, cancellationToken);

            if (product is null)
                return ServiceResult<PurchaseInvoice>.Failure("أحد الأصناف غير موجود.");

            decimal factor = 1m;
            var unitId = product.BaseUnitId;
            var unitName = product.BaseUnit?.Name ?? "أساسية";
            if (line.UnitId.HasValue && line.UnitId.Value != product.BaseUnitId)
            {
                var addUnit = product.AdditionalUnits.FirstOrDefault(u => u.UnitId == line.UnitId.Value);
                if (addUnit is null || addUnit.ConversionFactorToBase <= 0m)
                    return ServiceResult<PurchaseInvoice>.Failure($"الوحدة غير معرفة للصنف ({product.Name}).");
                factor = addUnit.ConversionFactorToBase;
                unitId = addUnit.UnitId;
                unitName = addUnit.Unit?.Name ?? "إضافية";
            }

            var baseQty = MoneyRules.RoundQuantity(line.Quantity * factor);
            var lineNet = MoneyRules.RoundAmount(line.Quantity * line.UnitPurchasePrice - line.DiscountAmount);
            if (lineNet < 0m) return ServiceResult<PurchaseInvoice>.Failure("الخصم أكبر من قيمة السطر.");

            subtotal = MoneyRules.RoundAmount(subtotal + lineNet);
            prepared.Add((product, unitId, unitName, factor, MoneyRules.RoundQuantity(line.Quantity), baseQty, MoneyRules.RoundCost(line.UnitPurchasePrice), MoneyRules.RoundAmount(line.DiscountAmount), lineNet, line.VariantId));
        }

        var invoiceDiscount = MoneyRules.RoundAmount(request.DiscountAmount);
        var netTotal = MoneyRules.RoundAmount(subtotal - invoiceDiscount);
        if (netTotal < 0m) return ServiceResult<PurchaseInvoice>.Failure("الخصم أكبر من إجمالي فاتورة الشراء.");

        decimal paidAmount = request.PaymentMethod switch
        {
            PaymentMethod.Cash => netTotal,
            PaymentMethod.Credit => 0m,
            PaymentMethod.Partial => MoneyRules.RoundAmount(request.PaidAmount),
            _ => 0m
        };

        if (paidAmount < 0m || paidAmount > netTotal)
            return ServiceResult<PurchaseInvoice>.Failure("المبلغ المدفوع يجب أن يكون بين صفر وصافي الفاتورة.");

        var remainingAmount = MoneyRules.RoundAmount(netTotal - paidAmount);
        if (remainingAmount > 0m && supplier is null)
            return ServiceResult<PurchaseInvoice>.Failure("يجب اختيار مورد مسجل للشراء الآجل أو الدفع الجزئي.");

        if (paidAmount > 0m)
        {
            var cashBox = await JournalPostingHelper.GetOrThrowCashBoxAsync(db, request.StoreId, request.CashBoxId, cancellationToken);
            if (cashBox.CurrentBalance < paidAmount)
                return ServiceResult<PurchaseInvoice>.Failure($"رصيد الصندوق غير كافٍ ({MoneyRules.Format(cashBox.CurrentBalance)}).");

            cashBox.CurrentBalance = MoneyRules.RoundAmount(cashBox.CurrentBalance - paidAmount);
            db.CashTransactions.Add(new CashTransaction
            {
                StoreId = request.StoreId,
                TransactionNumber = await SequenceGenerator.NextNumberInContextAsync(db, request.StoreId, DocumentType.CashTransaction, cancellationToken),
                CashBoxId = cashBox.Id,
                TransactionType = CashTransactionType.CashPurchase,
                Direction = CashDirection.Out,
                Amount = paidAmount,
                BalanceAfter = cashBox.CurrentBalance,
                TransactionDateUtc = DateTime.UtcNow,
                ReferenceType = "PurchaseInvoice",
                ReferenceId = invoice.Id,
                ReferenceNumber = invNo,
                Description = $"سداد فاتورة شراء {invNo} ({invoice.SupplierNameSnapshot})",
                UserId = _session.CurrentUserId,
                Username = _session.CurrentUsername
            });
        }

        // Allocate invoice-level discount proportionally into effective unit cost base so Inventory == NetTotal.
        decimal allocatedSoFar = 0m;
        for (var i = 0; i < prepared.Count; i++)
        {
            var row = prepared[i];
            decimal lineAllocatedNet;
            if (subtotal == 0m)
                lineAllocatedNet = 0m;
            else if (i == prepared.Count - 1)
                lineAllocatedNet = MoneyRules.RoundAmount(netTotal - allocatedSoFar);
            else
                lineAllocatedNet = MoneyRules.RoundAmount(row.LineNet * netTotal / subtotal);

            allocatedSoFar = MoneyRules.RoundAmount(allocatedSoFar + lineAllocatedNet);
            var effectiveUnitCostBase = row.BaseQty > 0m ? MoneyRules.RoundCost(lineAllocatedNet / row.BaseQty) : 0m;

            var oldAvg = row.Product.AverageCost;
            var newAvg = MovingWeightedAverageCalculator.CalculateOnInbound(row.Product.CurrentQuantity, oldAvg, row.BaseQty, effectiveUnitCostBase);
            row.Product.CurrentQuantity = MoneyRules.RoundQuantity(row.Product.CurrentQuantity + row.BaseQty);
            row.Product.AverageCost = newAvg;
            row.Product.PurchasePrice = effectiveUnitCostBase;

            if (oldAvg != newAvg)
            {
                db.ProductPriceHistories.Add(new ProductPriceHistory
                {
                    StoreId = request.StoreId,
                    ProductId = row.Product.Id,
                    ChangeType = "AverageCost",
                    OldPrice = oldAvg,
                    NewPrice = newAvg,
                    ChangedByUserId = _session.CurrentUserId,
                    Reason = $"فاتورة شراء {invNo}"
                });
            }

            invoice.Items.Add(new PurchaseInvoiceItem
            {
                StoreId = request.StoreId,
                ProductId = row.Product.Id,
                VariantId = row.VariantId,
                ProductNameSnapshot = row.Product.Name,
                UnitId = row.UnitId,
                UnitNameSnapshot = row.UnitName,
                ConversionFactorToBase = row.Factor,
                Quantity = row.Qty,
                BaseQuantity = row.BaseQty,
                UnitPurchasePrice = row.UnitPrice,
                DiscountAmount = row.Discount,
                LineTotal = row.LineNet,
                EffectiveUnitCostBase = effectiveUnitCostBase
            });

            db.StockMovements.Add(new StockMovement
            {
                StoreId = request.StoreId,
                ProductId = row.Product.Id,
                VariantId = row.VariantId,
                MovementType = StockMovementType.PurchaseIn,
                QuantityChangeBase = row.BaseQty,
                BalanceAfterBase = row.Product.CurrentQuantity,
                UnitCost = effectiveUnitCostBase,
                TotalCost = lineAllocatedNet,
                ReferenceType = "PurchaseInvoice",
                ReferenceId = invoice.Id,
                ReferenceNumber = invNo,
                Reason = $"شراء فاتورة رقم {invNo}",
                UserId = _session.CurrentUserId,
                Username = _session.CurrentUsername,
                MovementDateUtc = DateTime.UtcNow
            });
        }

        invoice.Subtotal = subtotal;
        invoice.DiscountAmount = invoiceDiscount;
        invoice.NetTotal = netTotal;
        invoice.PaidAmount = paidAmount;
        invoice.RemainingAmount = remainingAmount;
        db.PurchaseInvoices.Add(invoice);

        if (supplier is not null)
        {
            supplier.TotalPurchases = MoneyRules.RoundAmount(supplier.TotalPurchases + netTotal);
            if (remainingAmount > 0m)
            {
                supplier.CurrentBalance = MoneyRules.RoundAmount(supplier.CurrentBalance + remainingAmount);
                db.SupplierLedgerEntries.Add(new SupplierLedgerEntry
                {
                    StoreId = request.StoreId,
                    SupplierId = supplier.Id,
                    TransactionType = PartyTransactionType.Invoice,
                    TransactionDateUtc = DateTime.UtcNow,
                    Credit = remainingAmount,
                    Debit = 0m,
                    BalanceAfter = supplier.CurrentBalance,
                    ReferenceType = "PurchaseInvoice",
                    ReferenceId = invoice.Id,
                    ReferenceNumber = invNo,
                    Description = $"فاتورة شراء آجل/جزئي رقم {invNo}",
                    UserId = _session.CurrentUserId,
                    Username = _session.CurrentUsername
                });
            }
        }

        var journalLines = new List<(string, decimal, decimal, string?)>();
        if (netTotal > 0m) journalLines.Add((JournalPostingHelper.InventoryCode, netTotal, 0m, $"مشتريات مخزون {invNo}"));
        if (paidAmount > 0m) journalLines.Add((JournalPostingHelper.CashCode, 0m, paidAmount, $"سداد نقدي {invNo}"));
        if (remainingAmount > 0m) journalLines.Add((JournalPostingHelper.AccountsPayableCode, 0m, remainingAmount, $"آجل {invoice.SupplierNameSnapshot}"));

        await JournalPostingHelper.PostEntryAsync(
            db, request.StoreId, jrnNo, $"فاتورة شراء {invNo} ({invoice.SupplierNameSnapshot})",
            "PurchaseInvoice", invoice.Id, invNo, _session.CurrentUserId, _session.CurrentUsername,
            journalLines, cancellationToken: cancellationToken);

        await db.SaveChangesAsync(cancellationToken);
        await tx.CommitAsync(cancellationToken);

        await _auditService.RecordAsync(AuditAction.PostInvoice, "PurchaseInvoice",
            $"ترحيل فاتورة شراء {invNo} — الإجمالي: {MoneyRules.Format(netTotal)} | المدفوع: {MoneyRules.Format(paidAmount)} | الآجل: {MoneyRules.Format(remainingAmount)}",
            entityId: invoice.Id.ToString(), storeIdOverride: request.StoreId, cancellationToken: cancellationToken);

        return ServiceResult<PurchaseInvoice>.Success(invoice);
    }

    public async Task<ServiceResult<PurchaseReturn>> ReturnPurchaseAsync(PurchaseReturnRequest request, CancellationToken cancellationToken = default)
    {
        if (request.Items is null || request.Items.Count == 0)
            return ServiceResult<PurchaseReturn>.Failure("يرجى اختيار صنف واحد على الأقل لمرتجع الشراء.");

        await using var db = await _dbFactory.CreateDbContextAsync(cancellationToken);
        await using var tx = await db.Database.BeginTransactionAsync(cancellationToken);

        var invoice = await db.PurchaseInvoices.Include(x => x.Items)
            .FirstOrDefaultAsync(x => x.StoreId == request.StoreId && x.Id == request.PurchaseInvoiceId && !x.IsDeleted, cancellationToken);
        if (invoice is null) return ServiceResult<PurchaseReturn>.Failure("فاتورة الشراء غير موجودة.");
        if (!request.ReceiveAsCash && !invoice.SupplierId.HasValue)
            return ServiceResult<PurchaseReturn>.Failure("لا يمكن خصم المرتجع من حساب مورد نقدي غير مسجل.");

        var retNo = await SequenceGenerator.NextNumberInContextAsync(db, request.StoreId, DocumentType.PurchaseReturn, cancellationToken);
        var jrnNo = await SequenceGenerator.NextNumberInContextAsync(db, request.StoreId, DocumentType.JournalEntry, cancellationToken);

        var purchaseReturn = new PurchaseReturn
        {
            StoreId = request.StoreId,
            ReturnNumber = retNo,
            PurchaseInvoiceId = invoice.Id,
            SupplierId = invoice.SupplierId,
            ReturnDateUtc = DateTime.UtcNow,
            Reason = request.Reason?.Trim() ?? $"مرتجع شراء من {invoice.InvoiceNumber}",
            UserId = _session.CurrentUserId,
            Username = _session.CurrentUsername
        };

        decimal totalReturnAmount = 0m;

        foreach (var reqItem in request.Items)
        {
            if (reqItem.QuantityToReturn <= 0m) continue;
            var item = invoice.Items.FirstOrDefault(i => i.Id == reqItem.PurchaseInvoiceItemId);
            if (item is null) return ServiceResult<PurchaseReturn>.Failure("سطر فاتورة الشراء غير موجود.");

            var returnBaseQty = MoneyRules.RoundQuantity(reqItem.QuantityToReturn * item.ConversionFactorToBase);
            var available = MoneyRules.RoundQuantity(item.BaseQuantity - item.ReturnedBaseQuantity);
            if (returnBaseQty > available)
                return ServiceResult<PurchaseReturn>.Failure($"الكمية المطلوب إرجاعها أكبر من المتاح ({item.ProductNameSnapshot}).");

            var product = await db.Products.FirstAsync(p => p.Id == item.ProductId, cancellationToken);
            if (product.CurrentQuantity < returnBaseQty)
                return ServiceResult<PurchaseReturn>.Failure($"الرصيد المخزني الحالي من ({product.Name}) غير كافٍ لإتمام المرتجع.");

            var lineValue = MoneyRules.RoundAmount(returnBaseQty * item.EffectiveUnitCostBase);
            product.CurrentQuantity = MoneyRules.RoundQuantity(product.CurrentQuantity - returnBaseQty);
            item.ReturnedBaseQuantity = MoneyRules.RoundQuantity(item.ReturnedBaseQuantity + returnBaseQty);

            purchaseReturn.Items.Add(new PurchaseReturnItem
            {
                StoreId = request.StoreId,
                PurchaseInvoiceItemId = item.Id,
                ProductId = product.Id,
                VariantId = item.VariantId,
                Quantity = MoneyRules.RoundQuantity(reqItem.QuantityToReturn),
                BaseQuantity = returnBaseQty,
                UnitCost = item.EffectiveUnitCostBase,
                LineTotal = lineValue
            });

            db.StockMovements.Add(new StockMovement
            {
                StoreId = request.StoreId,
                ProductId = product.Id,
                VariantId = item.VariantId,
                MovementType = StockMovementType.PurchaseReturnOut,
                QuantityChangeBase = -returnBaseQty,
                BalanceAfterBase = product.CurrentQuantity,
                UnitCost = item.EffectiveUnitCostBase,
                TotalCost = lineValue,
                ReferenceType = "PurchaseReturn",
                ReferenceId = purchaseReturn.Id,
                ReferenceNumber = retNo,
                Reason = purchaseReturn.Reason,
                UserId = _session.CurrentUserId,
                Username = _session.CurrentUsername,
                MovementDateUtc = DateTime.UtcNow
            });

            totalReturnAmount = MoneyRules.RoundAmount(totalReturnAmount + lineValue);
        }

        if (totalReturnAmount <= 0m && purchaseReturn.Items.Count == 0)
            return ServiceResult<PurchaseReturn>.Failure("لم يتم تحديد كميات صالحة لمرتجع الشراء.");

        purchaseReturn.TotalReturnAmount = totalReturnAmount;

        if (request.ReceiveAsCash)
        {
            var cashBox = await JournalPostingHelper.GetOrThrowCashBoxAsync(db, request.StoreId, request.CashBoxId, cancellationToken);
            purchaseReturn.CashReceivedAmount = totalReturnAmount;
            cashBox.CurrentBalance = MoneyRules.RoundAmount(cashBox.CurrentBalance + totalReturnAmount);
            db.CashTransactions.Add(new CashTransaction
            {
                StoreId = request.StoreId,
                TransactionNumber = await SequenceGenerator.NextNumberInContextAsync(db, request.StoreId, DocumentType.CashTransaction, cancellationToken),
                CashBoxId = cashBox.Id,
                TransactionType = CashTransactionType.PurchaseReturnReceipt,
                Direction = CashDirection.In,
                Amount = totalReturnAmount,
                BalanceAfter = cashBox.CurrentBalance,
                TransactionDateUtc = DateTime.UtcNow,
                ReferenceType = "PurchaseReturn",
                ReferenceId = purchaseReturn.Id,
                ReferenceNumber = retNo,
                Description = $"استرداد نقدي لمرتجع شراء {retNo}",
                UserId = _session.CurrentUserId,
                Username = _session.CurrentUsername
            });
        }
        else
        {
            var supplier = await db.Suppliers.FirstAsync(s => s.Id == invoice.SupplierId!.Value, cancellationToken);
            purchaseReturn.PayableReducedAmount = totalReturnAmount;
            supplier.CurrentBalance = MoneyRules.RoundAmount(supplier.CurrentBalance - totalReturnAmount);
            db.SupplierLedgerEntries.Add(new SupplierLedgerEntry
            {
                StoreId = request.StoreId,
                SupplierId = supplier.Id,
                TransactionType = PartyTransactionType.Return,
                TransactionDateUtc = DateTime.UtcNow,
                Credit = 0m,
                Debit = totalReturnAmount,
                BalanceAfter = supplier.CurrentBalance,
                ReferenceType = "PurchaseReturn",
                ReferenceId = purchaseReturn.Id,
                ReferenceNumber = retNo,
                Description = $"مرتجع شراء {retNo} (فاتورة {invoice.InvoiceNumber})",
                UserId = _session.CurrentUserId,
                Username = _session.CurrentUsername
            });
        }

        invoice.Status = invoice.Items.All(i => i.ReturnedBaseQuantity >= i.BaseQuantity)
            ? InvoiceStatus.Returned
            : InvoiceStatus.PartiallyReturned;
        db.PurchaseReturns.Add(purchaseReturn);

        await JournalPostingHelper.PostEntryAsync(
            db, request.StoreId, jrnNo, $"مرتجع شراء {retNo} للفاتورة {invoice.InvoiceNumber}",
            "PurchaseReturn", purchaseReturn.Id, retNo, _session.CurrentUserId, _session.CurrentUsername,
            [
                (request.ReceiveAsCash ? JournalPostingHelper.CashCode : JournalPostingHelper.AccountsPayableCode, totalReturnAmount, 0m, $"استرداد مرتجع {retNo}"),
                (JournalPostingHelper.InventoryCode, 0m, totalReturnAmount, $"تخفيض مخزون {retNo}")
            ], isReversal: true, cancellationToken: cancellationToken);

        await db.SaveChangesAsync(cancellationToken);
        await tx.CommitAsync(cancellationToken);

        return ServiceResult<PurchaseReturn>.Success(purchaseReturn);
    }

    public async Task<IReadOnlyList<PurchaseInvoiceListItem>> GetInvoicesAsync(Guid storeId, DateTime? fromUtc = null, DateTime? toUtc = null, CancellationToken cancellationToken = default)
    {
        await using var db = await _dbFactory.CreateDbContextAsync(cancellationToken);
        var q = db.PurchaseInvoices.AsNoTracking().Where(x => x.StoreId == storeId && !x.IsDeleted);
        if (fromUtc.HasValue) q = q.Where(x => x.InvoiceDateUtc >= fromUtc.Value);
        if (toUtc.HasValue) q = q.Where(x => x.InvoiceDateUtc <= toUtc.Value);

        var rows = await q.OrderByDescending(x => x.InvoiceDateUtc).Take(500).ToListAsync(cancellationToken);
        return rows.Select(x => new PurchaseInvoiceListItem(
            x.Id, x.InvoiceNumber, x.SupplierInvoiceNumber, x.InvoiceDateUtc, x.SupplierNameSnapshot,
            JournalPostingHelper.GetArabicPaymentMethod(x.PaymentMethod),
            JournalPostingHelper.GetArabicInvoiceStatus(x.Status), x.Status,
            x.NetTotal, x.PaidAmount, x.RemainingAmount, x.Username)).ToList();
    }

    public async Task<PurchaseInvoice?> GetInvoiceDetailAsync(Guid storeId, Guid invoiceId, CancellationToken cancellationToken = default)
    {
        await using var db = await _dbFactory.CreateDbContextAsync(cancellationToken);
        return await db.PurchaseInvoices.AsNoTracking()
            .Include(x => x.Items)
            .Include(x => x.Returns).ThenInclude(r => r.Items)
            .FirstOrDefaultAsync(x => x.StoreId == storeId && x.Id == invoiceId && !x.IsDeleted, cancellationToken);
    }
}
