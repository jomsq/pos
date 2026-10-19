using Contracts.Inventory;

namespace UI.Features.Inventory;

/// <summary>
/// A new stock adjustment. Property names match <see cref="CreateAdjustmentRequest"/>.
/// Qty is typed as a positive amount to remove for Damaged / Expired / Lost; Found / correction takes a signed amount.
/// </summary>
public sealed class AdjustmentForm
{
    public Guid? ProductId { get; set; }

    public AdjustmentReason Reason { get; set; } = AdjustmentReason.Damaged;

    public string QtyText { get; set; } = "";

    public string? Note { get; set; }

    public bool RemovesStock => Reason != AdjustmentReason.FoundCorrection;

    public decimal? Typed => Services.Fmt.ParseDecimal(QtyText.Replace('−', '-'));

    /// <summary>Signed base-unit quantity sent to the API; null while the field is empty or not a number.</summary>
    public decimal? Qty => Typed is { } typed ? (RemovesStock ? -Math.Abs(typed) : typed) : null;

    public CreateAdjustmentRequest ToRequest(string? approvalToken) => new()
    {
        ProductId = ProductId ?? Guid.Empty,
        Reason = Reason,
        Qty = Qty ?? 0,
        Note = string.IsNullOrWhiteSpace(Note) ? null : Note.Trim(),
        ApprovalToken = approvalToken,
    };

    public IEnumerable<(string Field, string Key)> Problems()
    {
        if (ProductId is null)
        {
            yield return (nameof(ProductId), "Adj.ProductRequired");
        }

        if (Typed is not { } typed || typed == 0)
        {
            yield return (nameof(Qty), "Adj.QtyRequired");
        }
        else if (RemovesStock && typed < 0)
        {
            yield return (nameof(Qty), "Adj.QtyPositive");
        }
    }
}
