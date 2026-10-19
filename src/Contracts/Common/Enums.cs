using System.Text.Json.Serialization;

namespace Contracts.Common;

[JsonConverter(typeof(JsonStringEnumConverter<UserRole>))]
public enum UserRole
{
    Owner,
    Manager,
    Cashier,
}

[JsonConverter(typeof(JsonStringEnumConverter<CustomerType>))]
public enum CustomerType
{
    Retail,
    Wholesale,
    Dealer,
}

/// <summary>How a price tier is applied: automatically from a minimum quantity, or only when picked.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<TierMode>))]
public enum TierMode
{
    MinQty,
    Manual,
}

/// <summary>Why a cart line got its price tier.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<TierSource>))]
public enum TierSource
{
    Auto,
    Customer,
    Override,
}

[JsonConverter(typeof(JsonStringEnumConverter<DiscountKind>))]
public enum DiscountKind
{
    None,
    /// <summary>Senior citizen / PWD: VAT removed, then 20% off eligible lines.</summary>
    ScPwd,
    /// <summary>Senior citizen / PWD 5% on basic necessities and prime commodities.</summary>
    Bnpc,
    Manual,
}

[JsonConverter(typeof(JsonStringEnumConverter<PaymentMethod>))]
public enum PaymentMethod
{
    Cash,
    GCash,
    Maya,
    Card,
}

[JsonConverter(typeof(JsonStringEnumConverter<PermissionMode>))]
public enum PermissionMode
{
    Allowed,
    Pin,
    Denied,
}

[JsonConverter(typeof(JsonStringEnumConverter<PermissionKey>))]
public enum PermissionKey
{
    Sell,
    ScPwdDiscount,
    ManualDiscount,
    VoidLine,
    Refund,
    NoSaleDrawer,
    OverrideTier,
    EditProducts,
    ManageStock,
    ViewReports,
    ManageSettings,
    PaidOut,
    EndOfDay,
    EServices,
    ManageWallets,
}

[JsonConverter(typeof(JsonStringEnumConverter<ApprovalAction>))]
public enum ApprovalAction
{
    VoidLine,
    NoSaleDrawer,
    ManualDiscount,
    ShiftCloseShortage,
    Refund,
    Reprint,
    StockAdjustment,
    LotWriteOff,
    PaidOut,
    EndOfDay,
    WalletAdjust,
}

[JsonConverter(typeof(JsonStringEnumConverter<PaperWidth>))]
public enum PaperWidth
{
    Mm58,
    Mm80,
}

[JsonConverter(typeof(JsonStringEnumConverter<ShiftStatus>))]
public enum ShiftStatus
{
    Open,
    Closed,
}

/// <summary>Which ID the customer showed for an SC/PWD discount; BIR reports them separately.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<ScPwdType>))]
public enum ScPwdType
{
    Senior,
    Pwd,
}
