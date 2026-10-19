using Contracts.Common;

namespace Domain.Entities;

public class Terminal
{
    public Guid Id { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public string? KeyHash { get; set; }
    public string? MachineId { get; set; }
    public string? SerialNo { get; set; }
    public string? PtuNo { get; set; }
    public PaperWidth PaperWidth { get; set; } = PaperWidth.Mm58;
    public string? PrinterName { get; set; }
    public bool AutoCut { get; set; }
    public bool DrawerViaPrinter { get; set; }

    /// <summary>
    /// True for an offline-capable counter that is the authority for its own gap-free SI and shift numbers.
    /// False keeps the server-allocated path (the web host and ordinary counters).
    /// </summary>
    public bool OwnsSequence { get; set; }

    /// <summary>Last sales invoice number issued on this terminal.</summary>
    public long SiCounter { get; set; }

    /// <summary>Last refund number issued on this terminal.</summary>
    public long RefundCounter { get; set; }

    /// <summary>Number of Z-readings run on this terminal.</summary>
    public int ZCounter { get; set; }

    /// <summary>BIR reset counter; stays 0 (there is no reset feature).</summary>
    public int ResetCounter { get; set; }

    /// <summary>Grand total of net sales up to the last Z-reading (never reset).</summary>
    public decimal AccumulatedSales { get; set; }

    public bool IsActive { get; set; } = true;
    public DateTime CreatedAt { get; set; }
}

/// <summary>Single row with the store's BIR header and rates.</summary>
public class StoreSettings
{
    public Guid Id { get; set; }
    public string StoreName { get; set; } = "";
    public string OperatorName { get; set; } = "";
    public string Address { get; set; } = "";
    public string VatRegTin { get; set; } = "";
    public string PosProviderName { get; set; } = "";
    public string AccreditationNo { get; set; } = "";
    public string ReceiptFooter { get; set; } = "";
    public bool VatRegistered { get; set; } = true;
    public bool PricesIncludeVat { get; set; } = true;
    public decimal VatRate { get; set; } = 0.12m;
    public decimal ScPwdRate { get; set; } = 0.20m;
    public decimal BnpcRate { get; set; } = 0.05m;
    public decimal ManagerManualDiscountMax { get; set; } = 0.15m;
    public decimal MarginWarnFloor { get; set; } = 0.06m;
    public decimal ShortageApprovalThreshold { get; set; } = 20m;
    public DateTime UpdatedAt { get; set; }
}

public enum CashCountPhase
{
    Open,
    Close,
}

public class Shift
{
    public Guid Id { get; set; }
    public int Number { get; set; }
    public Guid TerminalId { get; set; }
    public Terminal? Terminal { get; set; }
    public Guid CashierId { get; set; }
    public AppUser? Cashier { get; set; }
    public DateTime OpenedAt { get; set; }
    public DateTime? ClosedAt { get; set; }
    public decimal OpeningFloat { get; set; }
    public decimal OpeningLooseCoins { get; set; }
    public decimal? CountedCash { get; set; }
    public decimal ClosingLooseCoins { get; set; }
    public decimal? ExpectedCash { get; set; }
    public decimal? Variance { get; set; }
    public decimal? FloatLeft { get; set; }
    public string? Note { get; set; }
    public Guid? ClosedById { get; set; }
    public AppUser? ClosedBy { get; set; }
    public Guid? ApprovedById { get; set; }
    public ShiftStatus Status { get; set; }

    /// <summary>Last held-sale number used in this shift (H-01, H-02...).</summary>
    public int HeldSaleCounter { get; set; }

    public List<ShiftCashCount> CashCounts { get; set; } = [];
}

public class ShiftCashCount
{
    public Guid Id { get; set; }
    public Guid ShiftId { get; set; }
    public CashCountPhase Phase { get; set; }
    public decimal Denomination { get; set; }
    public bool IsCoin { get; set; }
    public int Count { get; set; }
}
