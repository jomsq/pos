using Contracts.Catalog;
using Contracts.Common;
using UI.Platform;

namespace UI.Printing;

public enum LabelSize
{
    /// <summary>38 × 25 mm roll on a thermal label printer: item stickers.</summary>
    Roll38x25,

    /// <summary>50 × 30 mm roll: bigger price.</summary>
    Roll50x30,

    /// <summary>A4 sticker paper, 3 × 8 labels of 70 × 37 mm, on a regular printer.</summary>
    A4Sheet,

    /// <summary>A4 sheet cut into shelf price tags (3 × 7 of 70 × 42 mm), price first.</summary>
    ShelfTag,
}

/// <summary>
/// Physical size (mm, for printing) and preview size (px, as in the design) of one label.
/// Sheet sizes put <see cref="Columns"/> × <see cref="Rows"/> labels on each A4 page; rolls print one label per page.
/// </summary>
public sealed record LabelSpec(
    LabelSize Size,
    PrintPageSize Page,
    double WidthMm,
    double HeightMm,
    int Columns,
    int Rows,
    double NameMm,
    double PriceMm,
    double TierMm,
    double BarsMm,
    double CodeMm,
    double PaddingMm,
    int PreviewWidth,
    int PreviewHeight,
    int PreviewColumns,
    string PreviewPad,
    string PreviewName,
    string PreviewPrice,
    string PreviewTier,
    string PreviewBars,
    string PreviewCode,
    string PreviewSheetPad,
    string PreviewGap)
{
    public bool IsSheet => Page is PrintPageSize.A4 or PrintPageSize.Letter;

    public int PerPage => IsSheet ? Columns * Rows : 1;

    /// <summary>Shelf tags lead with the price.</summary>
    public bool PriceFirst => Size == LabelSize.ShelfTag;
}

/// <summary>One printed label; all text is already formatted.</summary>
public sealed record LabelItem(string Name, string Price, string? Tier, string? Barcode);

public static class LabelLayout
{
    public const int MaxCopies = 99;

    public static readonly IReadOnlyList<LabelSize> Sizes = [LabelSize.Roll38x25, LabelSize.Roll50x30, LabelSize.A4Sheet, LabelSize.ShelfTag];

    public static LabelSpec Spec(LabelSize size) => size switch
    {
        LabelSize.Roll50x30 => new(size, PrintPageSize.Label50x30, 50, 30, 1, 1, 3.0, 5.6, 2.5, 7, 2.3, 2,
            200, 120, 3, "8px", "12px", "22px", "10px", "28px", "9px", "12px", "8px"),
        LabelSize.A4Sheet => new(size, PrintPageSize.A4, 70, 37, 3, 8, 3.4, 6.2, 2.9, 9, 2.6, 3,
            176, 93, 3, "7px", "10px", "17px", "9px", "22px", "8px", "20px 14px", "0"),
        LabelSize.ShelfTag => new(size, PrintPageSize.A4, 70, 42, 3, 7, 3.6, 10, 3.2, 7, 2.6, 3.5,
            220, 130, 3, "10px", "13px", "34px", "12px", "22px", "9px", "16px", "10px"),
        _ => new(LabelSize.Roll38x25, PrintPageSize.Label38x25, 38, 25, 1, 1, 2.5, 4.4, 2.2, 6, 2, 1.5,
            152, 100, 4, "6px", "10px", "17px", "9px", "22px", "8px", "12px", "8px"),
    };

    /// <summary>"12+ ₱15.00": the first minimum-quantity tier. Manual tiers (dealer, suki) are never printed.</summary>
    public static (decimal MinQty, decimal Price)? WholesaleTier(IReadOnlyList<PriceTierDto> tiers) =>
        tiers.Where(t => t.Mode == TierMode.MinQty && t.MinQty is > 0)
            .OrderBy(t => t.MinQty)
            .Select(t => ((decimal MinQty, decimal Price)?)(t.MinQty!.Value, t.Price))
            .FirstOrDefault();

    /// <summary>Repeats each product by its copies, in list order.</summary>
    public static IReadOnlyList<LabelItem> Expand(IEnumerable<(LabelItem Item, int Copies)> picks) =>
        picks.SelectMany(p => Enumerable.Repeat(p.Item, Math.Clamp(p.Copies, 0, MaxCopies))).ToList();
}
