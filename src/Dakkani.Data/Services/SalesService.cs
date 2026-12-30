using Dakkani.Application.Abstractions;
using Dakkani.Application.Common;
using Dakkani.Domain.Accounting;
using Dakkani.Domain.Common;
using Dakkani.Domain.Entities;
using Dakkani.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace Dakkani.Data.Services;

public sealed class SalesService : ISalesService
{
    private readonly IDbContextFactory<DakkaniDbContext> _dbFactory;
    private readonly ISequenceGenerator _sequenceGenerator;
    private readonly IAuditService _auditService;
    private readonly ICurrentSession _session;

    public SalesService(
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

    public async Task<ServiceResult<SaleInvoice>> PostSaleAsync(SaleCreateRequest request, CancellationToken cancellationToken = default)
    {
        if (request.Items is null || request.Items.Count == 0)
            return ServiceResult<SaleInvoice>.Failure("يجب إضافة صنف واحد على الأقل للفاتورة.");
        if (request.DiscountAmount < 0m)
            return ServiceResult<SaleInvoice>.Failure("الخصم لا يمكن أن يكون سالباً.");

        await using var db = await _dbFactory.CreateDbContextAsync(cancellationToken);

        if (!string.IsNullOrWhiteSpace(request.IdempotencyKey))
        {
            var existing = await db.SaleInvoices.AsNoTracking().Include(x => x.Items)
                .FirstOrDefaultAsync(x => x.StoreId == request.StoreId && x.IdempotencyKey == request.IdempotencyKey, cancellationToken);
            if (existing is not null) return ServiceResult<SaleInvoice>.Success(existing);
        }

        await using var tx = await db.Database.BeginTransactionAsync(cancellationToken);

        Customer? customer = null;
        if (request.CustomerId.HasValue)
        {
            customer = await db.Customers.FirstOrDefaultAsync(x => x.StoreId == request.StoreId && x.Id == request.CustomerId.Value && !x.IsDeleted, cancellationToken);
            if (customer is null)
                return ServiceResult<SaleInvoice>.Failure("الزبون المحدد غير موجود.");
        }

        var invNo = await SequenceGenerator.NextNumberInContextAsync(db, request.StoreId, DocumentType.SaleInvoice, cancellationToken);
        var jrnNo = await SequenceGenerator.NextNumberInContextAsync(db, request.StoreId, DocumentType.JournalEntry, cancellationToken);

        var invoice = new SaleInvoice
        {
            StoreId = request.StoreId,
            InvoiceNumber = invNo,
            InvoiceDateUtc = DateTime.UtcNow,
            CustomerId = customer?.Id,
            CustomerNameSnapshot = customer?.Name ?? "زبون نقدي",
            PaymentMethod = request.PaymentMethod,
            Status = InvoiceStatus.Posted,
            Notes = request.Notes?.Trim(),
            IdempotencyKey = request.IdempotencyKey,
            UserId = _session.CurrentUserId,
            Username = _session.CurrentUsername
        };

        decimal subtotal = 0m;
        decimal totalCogs = 0m;

        foreach (var line in request.Items)
        {
            if (line.Quantity <= 0m)
                return ServiceResult<SaleInvoice>.Failure("الكمية يجب أن تكون أكبر من صفر.");
            if (line.UnitPrice < 0m || line.DiscountAmount < 0m)
                return ServiceResult<SaleInvoice>.Failure("الأسعار والخصومات لا يمكن أن تكون سالبة.");

            var product = await db.Products
                .Include(p => p.BaseUnit)
                .Include(p => p.AdditionalUnits.Where(u => !u.IsDeleted)).ThenInclude(u => u.Unit)
                .FirstOrDefaultAsync(p => p.StoreId == request.StoreId && p.Id == line.ProductId && !p.IsDeleted && p.IsActive, cancellationToken);

            if (product is null)
                return ServiceResult<SaleInvoice>.Failure("أحد الأصناف المحددة غير موجود أو موقوف.");

            decimal factor = 1m;
            var unitId = product.BaseUnitId;
            var unitName = product.BaseUnit?.Name ?? "أساسية";
            if (line.UnitId.HasValue && line.UnitId.Value != product.BaseUnitId)
            {
                var addUnit = product.AdditionalUnits.FirstOrDefault(u => u.UnitId == line.UnitId.Value);
                if (addUnit is null || addUnit.ConversionFactorToBase <= 0m)
                    return ServiceResult<SaleInvoice>.Failure($"الوحدة المختارة غير معرفة للصنف ({product.Name}).");
                factor = addUnit.ConversionFactorToBase;
                unitId = addUnit.UnitId;
                unitName = addUnit.Unit?.Name ?? "إضافية";
            }

            var baseQty = MoneyRules.RoundQuantity(line.Quantity * factor);
            if (product.CurrentQuantity < baseQty)
                return ServiceResult<SaleInvoice>.Failure($"الكمية المتاحة من ({product.Name}) غير كافية. المتاح: {product.CurrentQuantity:0.####}، المطلوب: {baseQty:0.####}");

            var lineGross = MoneyRules.RoundAmount(line.Quantity * line.UnitPrice);
            var lineNet = MoneyRules.RoundAmount(lineGross - line.DiscountAmount);
            if (lineNet < 0m)
                return ServiceResult<SaleInvoice>.Failure($"الخصم أكبر من إجمالي السطر للصنف ({product.Name}).");

            var unitCostSnapshot = product.AverageCost;
            var lineCost = MoneyRules.RoundAmount(baseQty * unitCostSnapshot);

            product.CurrentQuantity = MoneyRules.RoundQuantity(product.CurrentQuantity - baseQty);

            invoice.Items.Add(new SaleInvoiceItem
            {
                StoreId = request.StoreId,
                ProductId = product.Id,
                VariantId = line.VariantId,
                ProductNameSnapshot = product.Name,
                UnitId = unitId,
                UnitNameSnapshot = unitName,
                ConversionFactorToBase = factor,
                Quantity = MoneyRules.RoundQuantity(line.Quantity),
                BaseQuantity = baseQty,
                UnitPrice = MoneyRules.RoundAmount(line.UnitPrice),
                DiscountAmount = MoneyRules.RoundAmount(line.DiscountAmount),
                LineTotal = lineNet,
                UnitCostBaseSnapshot = unitCostSnapshot,
                TotalCostSnapshot = lineCost
            });

            db.StockMovements.Add(new StockMovement
            {
                StoreId = request.StoreId,
                ProductId = product.Id,
                VariantId = line.VariantId,
                MovementType = StockMovementType.SaleOut,
                QuantityChangeBase = -baseQty,
                BalanceAfterBase = product.CurrentQuantity,
                UnitCost = unitCostSnapshot,
                TotalCost = lineCost,
                ReferenceType = "SaleInvoice",
                ReferenceId = invoice.Id,
                ReferenceNumber = invNo,
                Reason = $"بيع فاتورة رقم {invNo}",
                UserId = _session.CurrentUserId,
                Username = _session.CurrentUsername,
                MovementDateUtc = DateTime.UtcNow
            });

            subtotal = MoneyRules.RoundAmount(subtotal + lineNet);
            totalCogs = MoneyRules.RoundAmount(totalCogs + lineCost);
        }

        var invoiceDiscount = MoneyRules.RoundAmount(request.DiscountAmount);
        var netTotal = MoneyRules.RoundAmount(subtotal - invoiceDiscount);
        if (netTotal < 0m)
            return ServiceResult<SaleInvoice>.Failure("إجمالي الخصم أكبر من قيمة الفاتورة.");

        decimal paidAmount = request.PaymentMethod switch
        {
            PaymentMethod.Cash => netTotal,
            PaymentMethod.Credit => 0m,
            PaymentMethod.Partial => MoneyRules.RoundAmount(request.PaidAmount),
            _ => 0m
        };

        if (paidAmount < 0m || paidAmount > netTotal)
            return ServiceResult<SaleInvoice>.Failure("المبلغ المدفوع يجب أن يكون بين صفر وصافي الفاتورة.");

        var remainingAmount = MoneyRules.RoundAmount(netTotal - paidAmount);
        if (remainingAmount > 0m && customer is null)
            return ServiceResult<SaleInvoice>.Failure("يجب اختيار زبون مسجل للبيع الآجل أو الدفع الجزئي.");

        invoice.Subtotal = subtotal;
        invoice.DiscountAmount = invoiceDiscount;
        invoice.NetTotal = netTotal;
        invoice.PaidAmount = paidAmount;
        invoice.RemainingAmount = remainingAmount;
        invoice.TotalCostOfGoodsSold = totalCogs;

        db.SaleInvoices.Add(invoice);

        if (paidAmount > 0m)
        {
            var cashBox = await JournalPostingHelper.GetOrThrowCashBoxAsync(db, request.StoreId, request.CashBoxId, cancellationToken);
            cashBox.CurrentBalance = MoneyRules.RoundAmount(cashBox.CurrentBalance + paidAmount);
            db.CashTransactions.Add(new CashTransaction
            {
                StoreId = request.StoreId,
                TransactionNumber = await SequenceGenerator.NextNumberInContextAsync(db, request.StoreId, DocumentType.CashTransaction, cancellationToken),
                CashBoxId = cashBox.Id,
                TransactionType = CashTransactionType.CashSale,
                Direction = CashDirection.In,
                Amount = paidAmount,
                BalanceAfter = cashBox.CurrentBalance,
                TransactionDateUtc = DateTime.UtcNow,
                ReferenceType = "SaleInvoice",
                ReferenceId = invoice.Id,
                ReferenceNumber = invNo,
                Description = $"تحصيل فاتورة بيع {invNo} ({invoice.CustomerNameSnapshot})",
                UserId = _session.CurrentUserId,
                Username = _session.CurrentUsername
            });
        }

        if (customer is not null)
        {
            customer.TotalPurchases = MoneyRules.RoundAmount(customer.TotalPurchases + netTotal);
            if (remainingAmount > 0m)
            {
                customer.CurrentBalance = MoneyRules.RoundAmount(customer.CurrentBalance + remainingAmount);
                db.CustomerLedgerEntries.Add(new CustomerLedgerEntry
                {
                    StoreId = request.StoreId,
                    CustomerId = customer.Id,
                    TransactionType = PartyTransactionType.Invoice,
                    TransactionDateUtc = DateTime.UtcNow,
                    Debit = remainingAmount,
                    Credit = 0m,
                    BalanceAfter = customer.CurrentBalance,
                    ReferenceType = "SaleInvoice",
                    ReferenceId = invoice.Id,
                    ReferenceNumber = invNo,
                    Description = $"فاتورة بيع آجل/جزئي رقم {invNo}",
                    UserId = _session.CurrentUserId,
                    Username = _session.CurrentUsername
                });
            }
        }

        var journalLines = new List<(string, decimal, decimal, string?)>();
        if (paidAmount > 0m) journalLines.Add((JournalPostingHelper.CashCode, paidAmount, 0m, $"قبض فاتورة {invNo}"));
        if (remainingAmount > 0m) journalLines.Add((JournalPostingHelper.AccountsReceivableCode, remainingAmount, 0m, $"آجل {invoice.CustomerNameSnapshot}"));
        if (netTotal > 0m) journalLines.Add((JournalPostingHelper.SalesRevenueCode, 0m, netTotal, $"مبيعات فاتورة {invNo}"));
        if (totalCogs > 0m)
        {
            journalLines.Add((JournalPostingHelper.CogsCode, totalCogs, 0m, $"تكلفة بضاعة مباعة {invNo}"));
            journalLines.Add((JournalPostingHelper.InventoryCode, 0m, totalCogs, $"صرف مخزون {invNo}"));
        }

        await JournalPostingHelper.PostEntryAsync(
            db, request.StoreId, jrnNo, $"فاتورة بيع {invNo} ({invoice.CustomerNameSnapshot})",
            "SaleInvoice", invoice.Id, invNo, _session.CurrentUserId, _session.CurrentUsername,
            journalLines, cancellationToken: cancellationToken);

        await db.SaveChangesAsync(cancellationToken);
        await tx.CommitAsync(cancellationToken);

        await _auditService.RecordAsync(AuditAction.PostInvoice, "SaleInvoice",
            $"ترحيل فاتورة بيع {invNo} — الإجمالي: {MoneyRules.Format(netTotal)} | المدفوع: {MoneyRules.Format(paidAmount)} | الآجل: {MoneyRules.Format(remainingAmount)}",
            entityId: invoice.Id.ToString(), storeIdOverride: request.StoreId, cancellationToken: cancellationToken);

        return ServiceResult<SaleInvoice>.Success(invoice);
    }

    public async Task<ServiceResult<SaleReturn>> ReturnSaleAsync(SaleReturnRequest request, CancellationToken cancellationToken = default)
    {
        if (request.Items is null || request.Items.Count == 0)
            return ServiceResult<SaleReturn>.Failure("يرجى اختيار صنف واحد على الأقل للاسترجاع.");

        await using var db = await _dbFactory.CreateDbContextAsync(cancellationToken);
        await using var tx = await db.Database.BeginTransactionAsync(cancellationToken);

        var invoice = await db.SaleInvoices
            .Include(x => x.Items)
            .FirstOrDefaultAsync(x => x.StoreId == request.StoreId && x.Id == request.SaleInvoiceId && !x.IsDeleted, cancellationToken);

        if (invoice is null)
            return ServiceResult<SaleReturn>.Failure("الفاتورة غير موجودة.");
        if (invoice.Status == InvoiceStatus.Voided)
            return ServiceResult<SaleReturn>.Failure("لا يمكن عمل مرتجع لفاتورة ملغاة.");
        if (!request.RefundAsCash && !invoice.CustomerId.HasValue)
            return ServiceResult<SaleReturn>.Failure("لا يمكن خصم المرتجع من الدين لزبون نقدي غير مسجل.");

        var retNo = await SequenceGenerator.NextNumberInContextAsync(db, request.StoreId, DocumentType.SaleReturn, cancellationToken);
        var jrnNo = await SequenceGenerator.NextNumberInContextAsync(db, request.StoreId, DocumentType.JournalEntry, cancellationToken);

        var saleReturn = new SaleReturn
        {
            StoreId = request.StoreId,
            ReturnNumber = retNo,
            SaleInvoiceId = invoice.Id,
            CustomerId = invoice.CustomerId,
            ReturnDateUtc = DateTime.UtcNow,
            Reason = request.Reason?.Trim() ?? $"مرتجع من فاتورة {invoice.InvoiceNumber}",
            UserId = _session.CurrentUserId,
            Username = _session.CurrentUsername
        };

        decimal totalReturnAmount = 0m;
        decimal totalCostReversed = 0m;

        foreach (var lineReq in request.Items)
        {
            if (lineReq.QuantityToReturn <= 0m) continue;
            var item = invoice.Items.FirstOrDefault(i => i.Id == lineReq.SaleInvoiceItemId);
            if (item is null)
                return ServiceResult<SaleReturn>.Failure("سطر الفاتورة غير موجود.");

            var returnBaseQty = MoneyRules.RoundQuantity(lineReq.QuantityToReturn * item.ConversionFactorToBase);
            var availableBase = MoneyRules.RoundQuantity(item.BaseQuantity - item.ReturnedBaseQuantity);
            if (returnBaseQty > availableBase)
                return ServiceResult<SaleReturn>.Failure($"الكمية المطلوب إرجاعها أكبر من المتاح للاسترجاع للصنف ({item.ProductNameSnapshot}).");

            var unitPriceEffective = item.Quantity > 0m ? MoneyRules.RoundAmount(item.LineTotal / item.Quantity) : 0m;
            var lineReturnValue = MoneyRules.RoundAmount(lineReq.QuantityToReturn * unitPriceEffective);
            var lineCostReverse = MoneyRules.RoundAmount(returnBaseQty * item.UnitCostBaseSnapshot);

            var product = await db.Products.FirstAsync(p => p.Id == item.ProductId, cancellationToken);
            product.AverageCost = MovingWeightedAverageCalculator.CalculateOnInbound(
                product.CurrentQuantity, product.AverageCost, returnBaseQty, item.UnitCostBaseSnapshot);
            product.CurrentQuantity = MoneyRules.RoundQuantity(product.CurrentQuantity + returnBaseQty);

            item.ReturnedBaseQuantity = MoneyRules.RoundQuantity(item.ReturnedBaseQuantity + returnBaseQty);

            saleReturn.Items.Add(new SaleReturnItem
            {
                StoreId = request.StoreId,
                SaleInvoiceItemId = item.Id,
                ProductId = item.ProductId,
                VariantId = item.VariantId,
                Quantity = MoneyRules.RoundQuantity(lineReq.QuantityToReturn),
                BaseQuantity = returnBaseQty,
                UnitPrice = unitPriceEffective,
                LineTotal = lineReturnValue,
                UnitCostBaseReversed = item.UnitCostBaseSnapshot
            });

            db.StockMovements.Add(new StockMovement
            {
                StoreId = request.StoreId,
                ProductId = product.Id,
                VariantId = item.VariantId,
                MovementType = StockMovementType.SaleReturnIn,
                QuantityChangeBase = returnBaseQty,
                BalanceAfterBase = product.CurrentQuantity,
                UnitCost = item.UnitCostBaseSnapshot,
                TotalCost = lineCostReverse,
                ReferenceType = "SaleReturn",
                ReferenceId = saleReturn.Id,
                ReferenceNumber = retNo,
                Reason = saleReturn.Reason,
                UserId = _session.CurrentUserId,
                Username = _session.CurrentUsername,
                MovementDateUtc = DateTime.UtcNow
            });

            totalReturnAmount = MoneyRules.RoundAmount(totalReturnAmount + lineReturnValue);
            totalCostReversed = MoneyRules.RoundAmount(totalCostReversed + lineCostReverse);
        }

        if (totalReturnAmount <= 0m && saleReturn.Items.Count == 0)
            return ServiceResult<SaleReturn>.Failure("لم يتم تحديد كميات صالحة للاسترجاع.");

        saleReturn.TotalReturnAmount = totalReturnAmount;
        saleReturn.TotalCostReversed = totalCostReversed;

        if (request.RefundAsCash)
        {
            var cashBox = await JournalPostingHelper.GetOrThrowCashBoxAsync(db, request.StoreId, request.CashBoxId, cancellationToken);
            if (cashBox.CurrentBalance < totalReturnAmount)
                return ServiceResult<SaleReturn>.Failure($"رصيد الصندوق غير كافٍ لرد المبلغ نقداً ({MoneyRules.Format(cashBox.CurrentBalance)}).");

            saleReturn.CashRefundedAmount = totalReturnAmount;
            cashBox.CurrentBalance = MoneyRules.RoundAmount(cashBox.CurrentBalance - totalReturnAmount);
            db.CashTransactions.Add(new CashTransaction
            {
                StoreId = request.StoreId,
                TransactionNumber = await SequenceGenerator.NextNumberInContextAsync(db, request.StoreId, DocumentType.CashTransaction, cancellationToken),
                CashBoxId = cashBox.Id,
                TransactionType = CashTransactionType.SaleReturnRefund,
                Direction = CashDirection.Out,
                Amount = totalReturnAmount,
                BalanceAfter = cashBox.CurrentBalance,
                TransactionDateUtc = DateTime.UtcNow,
                ReferenceType = "SaleReturn",
                ReferenceId = saleReturn.Id,
                ReferenceNumber = retNo,
                Description = $"رد نقدي لمرتجع بيع {retNo} (فاتورة {invoice.InvoiceNumber})",
                UserId = _session.CurrentUserId,
                Username = _session.CurrentUsername
            });
        }
        else
        {
            var customer = await db.Customers.FirstAsync(c => c.Id == invoice.CustomerId!.Value, cancellationToken);
            saleReturn.DebtCreditedAmount = totalReturnAmount;
            customer.CurrentBalance = MoneyRules.RoundAmount(customer.CurrentBalance - totalReturnAmount);
            db.CustomerLedgerEntries.Add(new CustomerLedgerEntry
            {
                StoreId = request.StoreId,
                CustomerId = customer.Id,
                TransactionType = PartyTransactionType.Return,
                TransactionDateUtc = DateTime.UtcNow,
                Debit = 0m,
                Credit = totalReturnAmount,
                BalanceAfter = customer.CurrentBalance,
                ReferenceType = "SaleReturn",
                ReferenceId = saleReturn.Id,
                ReferenceNumber = retNo,
                Description = $"مرتجع بيع {retNo} (فاتورة {invoice.InvoiceNumber})",
                UserId = _session.CurrentUserId,
                Username = _session.CurrentUsername
            });
        }

        var allReturned = invoice.Items.All(i => i.ReturnedBaseQuantity >= i.BaseQuantity);
        invoice.Status = allReturned ? InvoiceStatus.Returned : InvoiceStatus.PartiallyReturned;
        db.SaleReturns.Add(saleReturn);

        var journalLines = new List<(string, decimal, decimal, string?)>
        {
            (JournalPostingHelper.SalesReturnsCode, totalReturnAmount, 0m, $"مرتجع {retNo}"),
            (request.RefundAsCash ? JournalPostingHelper.CashCode : JournalPostingHelper.AccountsReceivableCode, 0m, totalReturnAmount, $"رد مرتجع {retNo}")
        };
        if (totalCostReversed > 0m)
        {
            journalLines.Add((JournalPostingHelper.InventoryCode, totalCostReversed, 0m, $"إعادة مخزون {retNo}"));
            journalLines.Add((JournalPostingHelper.CogsCode, 0m, totalCostReversed, $"عكس تكلفة {retNo}"));
        }

        await JournalPostingHelper.PostEntryAsync(
            db, request.StoreId, jrnNo, $"مرتجع بيع {retNo} للفاتورة {invoice.InvoiceNumber}",
            "SaleReturn", saleReturn.Id, retNo, _session.CurrentUserId, _session.CurrentUsername,
            journalLines, isReversal: true, cancellationToken: cancellationToken);

        await db.SaveChangesAsync(cancellationToken);
        await tx.CommitAsync(cancellationToken);

        await _auditService.RecordAsync(AuditAction.ReturnInvoice, "SaleReturn",
            $"مرتجع بيع {retNo} للفاتورة {invoice.InvoiceNumber} — المبلغ: {MoneyRules.Format(totalReturnAmount)}",
            entityId: saleReturn.Id.ToString(), storeIdOverride: request.StoreId, cancellationToken: cancellationToken);

        return ServiceResult<SaleReturn>.Success(saleReturn);
    }

    public async Task<ServiceResult> VoidSaleAsync(Guid storeId, Guid saleInvoiceId, string reason, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(reason))
            return ServiceResult.Failure("يجب كتابة سبب إلغاء الفاتورة للتوثيق المحاسبي.");

        await using var db = await _dbFactory.CreateDbContextAsync(cancellationToken);
        await using var tx = await db.Database.BeginTransactionAsync(cancellationToken);

        var invoice = await db.SaleInvoices.Include(x => x.Items)
            .FirstOrDefaultAsync(x => x.StoreId == storeId && x.Id == saleInvoiceId && !x.IsDeleted, cancellationToken);

        if (invoice is null) return ServiceResult.Failure("الفاتورة غير موجودة.");
        if (invoice.Status == InvoiceStatus.Voided) return ServiceResult.Failure("الفاتورة ملغاة مسبقاً.");
        if (invoice.Items.Any(i => i.ReturnedBaseQuantity > 0m))
            return ServiceResult.Failure("لا يمكن إلغاء فاتورة تم تنفيذ مرتجع عليها؛ أكمل استرجاع باقي الأصناف.");

        if (invoice.PaidAmount > 0m)
        {
            var cashBox = await JournalPostingHelper.GetOrThrowCashBoxAsync(db, storeId, null, cancellationToken);
            if (cashBox.CurrentBalance < invoice.PaidAmount)
                return ServiceResult.Failure($"رصيد الصندوق غير كافٍ لعكس المبلغ المدفوع ({MoneyRules.Format(invoice.PaidAmount)}).");

            cashBox.CurrentBalance = MoneyRules.RoundAmount(cashBox.CurrentBalance - invoice.PaidAmount);
            db.CashTransactions.Add(new CashTransaction
            {
                StoreId = storeId,
                TransactionNumber = await SequenceGenerator.NextNumberInContextAsync(db, storeId, DocumentType.CashTransaction, cancellationToken),
                CashBoxId = cashBox.Id,
                TransactionType = CashTransactionType.SaleReturnRefund,
                Direction = CashDirection.Out,
                Amount = invoice.PaidAmount,
                BalanceAfter = cashBox.CurrentBalance,
                TransactionDateUtc = DateTime.UtcNow,
                ReferenceType = "SaleVoid",
                ReferenceId = invoice.Id,
                ReferenceNumber = invoice.InvoiceNumber,
                Description = $"عكس نقدي لإلغاء الفاتورة {invoice.InvoiceNumber}: {reason.Trim()}",
                UserId = _session.CurrentUserId,
                Username = _session.CurrentUsername
            });
        }

        if (invoice.RemainingAmount > 0m && invoice.CustomerId.HasValue)
        {
            var customer = await db.Customers.FirstAsync(c => c.Id == invoice.CustomerId.Value, cancellationToken);
            customer.CurrentBalance = MoneyRules.RoundAmount(customer.CurrentBalance - invoice.RemainingAmount);
            customer.TotalPurchases = MoneyRules.RoundAmount(customer.TotalPurchases - invoice.NetTotal);
            db.CustomerLedgerEntries.Add(new CustomerLedgerEntry
            {
                StoreId = storeId,
                CustomerId = customer.Id,
                TransactionType = PartyTransactionType.Adjustment,
                TransactionDateUtc = DateTime.UtcNow,
                Debit = 0m,
                Credit = invoice.RemainingAmount,
                BalanceAfter = customer.CurrentBalance,
                ReferenceType = "SaleVoid",
                ReferenceId = invoice.Id,
                ReferenceNumber = invoice.InvoiceNumber,
                Description = $"عكس دين لإلغاء الفاتورة {invoice.InvoiceNumber}: {reason.Trim()}",
                UserId = _session.CurrentUserId,
                Username = _session.CurrentUsername
            });
        }

        foreach (var item in invoice.Items)
        {
            var product = await db.Products.FirstAsync(p => p.Id == item.ProductId, cancellationToken);
            product.AverageCost = MovingWeightedAverageCalculator.CalculateOnInbound(
                product.CurrentQuantity, product.AverageCost, item.BaseQuantity, item.UnitCostBaseSnapshot);
            product.CurrentQuantity = MoneyRules.RoundQuantity(product.CurrentQuantity + item.BaseQuantity);

            db.StockMovements.Add(new StockMovement
            {
                StoreId = storeId,
                ProductId = product.Id,
                MovementType = StockMovementType.SaleReturnIn,
                QuantityChangeBase = item.BaseQuantity,
                BalanceAfterBase = product.CurrentQuantity,
                UnitCost = item.UnitCostBaseSnapshot,
                TotalCost = item.TotalCostSnapshot,
                ReferenceType = "SaleVoid",
                ReferenceId = invoice.Id,
                ReferenceNumber = invoice.InvoiceNumber,
                Reason = $"إلغاء عكسي للفاتورة {invoice.InvoiceNumber}: {reason.Trim()}",
                UserId = _session.CurrentUserId,
                Username = _session.CurrentUsername,
                MovementDateUtc = DateTime.UtcNow
            });
        }

        var revLines = new List<(string, decimal, decimal, string?)>();
        if (invoice.NetTotal > 0m) revLines.Add((JournalPostingHelper.SalesRevenueCode, invoice.NetTotal, 0m, $"عكس إيراد {invoice.InvoiceNumber}"));
        if (invoice.PaidAmount > 0m) revLines.Add((JournalPostingHelper.CashCode, 0m, invoice.PaidAmount, $"عكس نقد {invoice.InvoiceNumber}"));
        if (invoice.RemainingAmount > 0m) revLines.Add((JournalPostingHelper.AccountsReceivableCode, 0m, invoice.RemainingAmount, $"عكس دين {invoice.InvoiceNumber}"));
        if (invoice.TotalCostOfGoodsSold > 0m)
        {
            revLines.Add((JournalPostingHelper.InventoryCode, invoice.TotalCostOfGoodsSold, 0m, $"إعادة مخزون {invoice.InvoiceNumber}"));
            revLines.Add((JournalPostingHelper.CogsCode, 0m, invoice.TotalCostOfGoodsSold, $"عكس تكلفة {invoice.InvoiceNumber}"));
        }

        var jrnNo = await SequenceGenerator.NextNumberInContextAsync(db, storeId, DocumentType.JournalEntry, cancellationToken);
        await JournalPostingHelper.PostEntryAsync(db, storeId, jrnNo, $"قيد عكسي لإلغاء الفاتورة {invoice.InvoiceNumber}",
            "SaleVoid", invoice.Id, invoice.InvoiceNumber, _session.CurrentUserId, _session.CurrentUsername,
            revLines, isReversal: true, cancellationToken: cancellationToken);

        invoice.Status = InvoiceStatus.Voided;
        invoice.VoidedAtUtc = DateTime.UtcNow;
        invoice.VoidReason = reason.Trim();

        await db.SaveChangesAsync(cancellationToken);
        await tx.CommitAsync(cancellationToken);

        await _auditService.RecordAsync(AuditAction.VoidInvoice, "SaleInvoice",
            $"إلغاء عكسي للفاتورة {invoice.InvoiceNumber} — السبب: {reason.Trim()}",
            entityId: invoice.Id.ToString(), storeIdOverride: storeId, cancellationToken: cancellationToken);

        return ServiceResult.Success();
    }

    public async Task<IReadOnlyList<SaleInvoiceListItem>> GetInvoicesAsync(Guid storeId, DateTime? fromUtc = null, DateTime? toUtc = null, CancellationToken cancellationToken = default)
    {
        await using var db = await _dbFactory.CreateDbContextAsync(cancellationToken);
        var q = db.SaleInvoices.AsNoTracking().Where(x => x.StoreId == storeId && !x.IsDeleted);
        if (fromUtc.HasValue) q = q.Where(x => x.InvoiceDateUtc >= fromUtc.Value);
        if (toUtc.HasValue) q = q.Where(x => x.InvoiceDateUtc <= toUtc.Value);

        var rows = await q.OrderByDescending(x => x.InvoiceDateUtc).Take(500).ToListAsync(cancellationToken);
        return rows.Select(x => new SaleInvoiceListItem(
            x.Id, x.InvoiceNumber, x.InvoiceDateUtc, x.CustomerNameSnapshot,
            JournalPostingHelper.GetArabicPaymentMethod(x.PaymentMethod),
            JournalPostingHelper.GetArabicInvoiceStatus(x.Status), x.Status,
            x.NetTotal, x.PaidAmount, x.RemainingAmount, x.TotalCostOfGoodsSold, x.Username)).ToList();
    }

    public async Task<SaleInvoice?> GetInvoiceDetailAsync(Guid storeId, Guid invoiceId, CancellationToken cancellationToken = default)
    {
        await using var db = await _dbFactory.CreateDbContextAsync(cancellationToken);
        return await db.SaleInvoices.AsNoTracking()
            .Include(x => x.Items)
            .Include(x => x.Returns).ThenInclude(r => r.Items)
            .FirstOrDefaultAsync(x => x.StoreId == storeId && x.Id == invoiceId && !x.IsDeleted, cancellationToken);
    }
}
