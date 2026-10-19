using Contracts.Inventory;
using Microsoft.EntityFrameworkCore;
using Pricing;

namespace Application.Common;

public static class DocumentKeys
{
    public const string PurchaseOrder = "PO";
    public const string StockReceipt = "RCV";
    public const string Adjustment = "ADJ";
    public const string StockCount = "COUNT";
}

/// <summary>Document numbers and the references shown in the movement history.</summary>
public static class DocumentRefs
{
    public const string Opening = "OPENING";

    public static string PurchaseOrder(long number) => $"PO-{number:D4}";

    public static string StockReceipt(long number) => $"RCV-{number:D4}";

    public static string Adjustment(long number) => $"ADJ-{number:D4}";

    public static string Sale(long siNumber) => "SI " + CashMath.FormatSiNo(siNumber);

    public static string StockCount(int number) => $"COUNT #{number}";

    /// <summary>"RF 00000021": a per-counter refund number, also the movement RefNo.</summary>
    public static string Refund(long number) => "RF " + CashMath.FormatSiNo(number);

    /// <summary>"ADJ-0087 found": the adjustment number and the reason in lower-case words.</summary>
    public static string AdjustmentMovement(string adjustmentNumber, AdjustmentReason reason) =>
        $"{adjustmentNumber} {ReasonWords(reason)}";

    public static string ReasonWords(AdjustmentReason reason) => reason switch
    {
        AdjustmentReason.Damaged => "damaged",
        AdjustmentReason.Expired => "expired",
        AdjustmentReason.LostStolen => "lost/stolen",
        AdjustmentReason.FoundCorrection => "found",
        _ => reason.ToString().ToLowerInvariant(),
    };
}

public interface IDocumentNumbers
{
    /// <summary>
    /// Allocates the next number for a key with an atomic upsert … RETURNING. Must run inside the caller's
    /// transaction: the sequence row stays locked until commit, so numbers are gap-free and concurrent callers serialize.
    /// </summary>
    Task<long> NextAsync(string key, CancellationToken ct);
}

public sealed class DocumentNumbers(IAppDbContext db) : IDocumentNumbers
{
    public async Task<long> NextAsync(string key, CancellationToken ct)
    {
        if (db.Database.CurrentTransaction is null)
        {
            throw new InvalidOperationException("Document numbers must be allocated inside a transaction.");
        }

        var values = await db.Database.SqlQuery<long>($"""
            INSERT INTO document_sequences (key, next) VALUES ({key}, 2)
            ON CONFLICT (key) DO UPDATE SET next = document_sequences.next + 1
            RETURNING next - 1 AS "Value"
            """).ToListAsync(ct);
        return values.Single();
    }
}
