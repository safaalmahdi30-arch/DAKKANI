using Dakkani.Application.Abstractions;
using Dakkani.Domain.Entities;
using Dakkani.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace Dakkani.Data;

public sealed class SequenceGenerator : ISequenceGenerator
{
    private readonly IDbContextFactory<DakkaniDbContext> _dbFactory;
    private static readonly SemaphoreSlim Gate = new(1, 1);

    public SequenceGenerator(IDbContextFactory<DakkaniDbContext> dbFactory)
    {
        _dbFactory = dbFactory;
    }

    public async Task<string> NextNumberAsync(
        Guid storeId,
        DocumentType documentType,
        CancellationToken cancellationToken = default)
    {
        await Gate.WaitAsync(cancellationToken);
        try
        {
            await using var db = await _dbFactory.CreateDbContextAsync(cancellationToken);
            var number = await NextNumberInContextAsync(db, storeId, documentType, cancellationToken);
            await db.SaveChangesAsync(cancellationToken);
            return number;
        }
        finally
        {
            Gate.Release();
        }
    }

    /// <summary>
    /// Allocates the next document sequence inside an existing DbContext/transaction
    /// to avoid SQLite dual-connection write locks and guarantee rollback atomicity.
    /// </summary>
    public static async Task<string> NextNumberInContextAsync(
        DakkaniDbContext db,
        Guid storeId,
        DocumentType documentType,
        CancellationToken cancellationToken = default)
    {
        var seq = db.DocumentSequences.Local
            .FirstOrDefault(x => x.StoreId == storeId && x.DocumentType == documentType)
            ?? await db.DocumentSequences
                .FirstOrDefaultAsync(x => x.StoreId == storeId && x.DocumentType == documentType, cancellationToken);

        if (seq is null)
        {
            seq = new DocumentSequence
            {
                StoreId = storeId,
                DocumentType = documentType,
                Prefix = GetDefaultPrefix(documentType),
                LastNumber = 0
            };
            db.DocumentSequences.Add(seq);
        }

        seq.LastNumber += 1;
        return $"{seq.Prefix}-{seq.LastNumber:D6}";
    }

    public static string GetDefaultPrefix(DocumentType type) => type switch
    {
        DocumentType.SaleInvoice => "INV",
        DocumentType.SaleReturn => "SRT",
        DocumentType.PurchaseInvoice => "PUR",
        DocumentType.PurchaseReturn => "PRT",
        DocumentType.Expense => "EXP",
        DocumentType.CashTransaction => "CSH",
        DocumentType.StockCount => "CNT",
        DocumentType.JournalEntry => "JRN",
        DocumentType.CustomerReceipt => "REC",
        DocumentType.SupplierPayment => "PAY",
        _ => "DOC"
    };
}
