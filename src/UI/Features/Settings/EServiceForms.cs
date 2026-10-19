using Contracts.EServices;

namespace UI.Features.Settings;

/// <summary>E-service settings fields; the load margin is edited as a percent. Rules come from <see cref="EServiceSettingsDto"/>.</summary>
public sealed class EServiceSettingsForm
{
    public decimal CashInOutFeePer500 { get; set; }

    public decimal LoadMarginPercent { get; set; }

    public decimal GCashLowThreshold { get; set; }

    public decimal LoadLowThreshold { get; set; }

    public decimal BillsLowThreshold { get; set; }

    public string? StoreGCashNumber { get; set; }

    public static EServiceSettingsForm From(EServiceSettingsDto s) => new()
    {
        CashInOutFeePer500 = s.CashInOutFeePer500,
        LoadMarginPercent = s.LoadMargin * 100m,
        GCashLowThreshold = s.GCashLowThreshold,
        LoadLowThreshold = s.LoadLowThreshold,
        BillsLowThreshold = s.BillsLowThreshold,
        StoreGCashNumber = s.StoreGCashNumber,
    };

    public EServiceSettingsDto ToDto() => new()
    {
        CashInOutFeePer500 = CashInOutFeePer500,
        LoadMargin = decimal.Round(LoadMarginPercent / 100m, 4),
        GCashLowThreshold = GCashLowThreshold,
        LoadLowThreshold = LoadLowThreshold,
        BillsLowThreshold = BillsLowThreshold,
        StoreGCashNumber = string.IsNullOrWhiteSpace(StoreGCashNumber) ? null : StoreGCashNumber.Trim(),
    };
}

/// <summary>Biller dialog fields; names match <see cref="SaveBillerRequest"/>.</summary>
public sealed class BillerForm
{
    public string Name { get; set; } = "";

    public string Category { get; set; } = "";

    public string AccountLabel { get; set; } = "";

    public decimal Fee { get; set; } = 15m;

    public bool IsActive { get; set; } = true;

    public static BillerForm From(BillerDto b) => new() { Name = b.Name, Category = b.Category, AccountLabel = b.AccountLabel, Fee = b.Fee, IsActive = b.IsActive };

    public SaveBillerRequest ToRequest() => new(Name.Trim(), Category.Trim(), AccountLabel.Trim(), Fee, IsActive);
}

/// <summary>Load promo dialog fields; names match <see cref="SaveLoadPromoRequest"/>. Network empty = every network.</summary>
public sealed class LoadPromoForm
{
    public string Label { get; set; } = "";

    public string Validity { get; set; } = "";

    public decimal Price { get; set; }

    public string Network { get; set; } = "";

    public bool IsActive { get; set; } = true;

    public static LoadPromoForm From(LoadPromoDto p) => new()
    {
        Label = p.Label,
        Validity = p.Validity,
        Price = p.Price,
        Network = p.Network?.ToString() ?? "",
        IsActive = p.IsActive,
    };

    public SaveLoadPromoRequest ToRequest() => new(
        Label.Trim(),
        Validity.Trim(),
        Price,
        Enum.TryParse<MobileNetwork>(Network, out var network) ? network : null,
        IsActive);
}
