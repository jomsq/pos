using Contracts.Settings;

namespace UI.Features.Settings;

/// <summary>Editable store settings; names match <see cref="StoreSettingsDto"/>. Rates are ratios (0.12 = 12%).</summary>
public sealed class StoreForm
{
    public string StoreName { get; set; } = "";

    public string OperatorName { get; set; } = "";

    public string Address { get; set; } = "";

    public string VatRegTin { get; set; } = "";

    public string PosProviderName { get; set; } = "";

    public string AccreditationNo { get; set; } = "";

    public string ReceiptFooter { get; set; } = "";

    public bool VatRegistered { get; set; }

    public bool PricesIncludeVat { get; set; }

    public decimal VatRate { get; set; }

    public decimal ScPwdRate { get; set; }

    public decimal BnpcRate { get; set; }

    public decimal ManagerManualDiscountMax { get; set; }

    public decimal MarginWarnFloor { get; set; }

    public decimal ShortageApprovalThreshold { get; set; }

    public static StoreForm From(StoreSettingsDto s) => new()
    {
        StoreName = s.StoreName,
        OperatorName = s.OperatorName,
        Address = s.Address,
        VatRegTin = s.VatRegTin,
        PosProviderName = s.PosProviderName,
        AccreditationNo = s.AccreditationNo,
        ReceiptFooter = s.ReceiptFooter,
        VatRegistered = s.VatRegistered,
        PricesIncludeVat = s.PricesIncludeVat,
        VatRate = s.VatRate,
        ScPwdRate = s.ScPwdRate,
        BnpcRate = s.BnpcRate,
        ManagerManualDiscountMax = s.ManagerManualDiscountMax,
        MarginWarnFloor = s.MarginWarnFloor,
        ShortageApprovalThreshold = s.ShortageApprovalThreshold,
    };

    public StoreSettingsDto ToDto() => new()
    {
        StoreName = StoreName.Trim(),
        OperatorName = OperatorName.Trim(),
        Address = Address.Trim(),
        VatRegTin = VatRegTin.Trim(),
        PosProviderName = PosProviderName.Trim(),
        AccreditationNo = AccreditationNo.Trim(),
        ReceiptFooter = ReceiptFooter.Trim(),
        VatRegistered = VatRegistered,
        PricesIncludeVat = PricesIncludeVat,
        VatRate = VatRate,
        ScPwdRate = ScPwdRate,
        BnpcRate = BnpcRate,
        ManagerManualDiscountMax = ManagerManualDiscountMax,
        MarginWarnFloor = MarginWarnFloor,
        ShortageApprovalThreshold = ShortageApprovalThreshold,
    };
}
