using System.Text.Json.Serialization;

namespace Contracts.Inventory;

[JsonConverter(typeof(JsonStringEnumConverter<PoStatus>))]
public enum PoStatus
{
    Draft,
    Sent,
    PartlyReceived,
    Received,
    Cancelled,
}

[JsonConverter(typeof(JsonStringEnumConverter<ReceiptStatus>))]
public enum ReceiptStatus
{
    Draft,
    Posted,
}

[JsonConverter(typeof(JsonStringEnumConverter<AdjustmentReason>))]
public enum AdjustmentReason
{
    Damaged,
    Expired,
    LostStolen,
    FoundCorrection,
}

[JsonConverter(typeof(JsonStringEnumConverter<StockCountStatus>))]
public enum StockCountStatus
{
    InProgress,
    Posted,
    Cancelled,
}

[JsonConverter(typeof(JsonStringEnumConverter<MovementType>))]
public enum MovementType
{
    Opening,
    Sale,
    Adjust,
    StockIn,
    CountVariance,
    WriteOff,
    Return,
}

[JsonConverter(typeof(JsonStringEnumConverter<LotFlag>))]
public enum LotFlag
{
    None,
    SellFirst,
    MarkDown,
}

[JsonConverter(typeof(JsonStringEnumConverter<ExpiryStatus>))]
public enum ExpiryStatus
{
    Expired,
    Within7Days,
    Within30Days,
    Later,
}
