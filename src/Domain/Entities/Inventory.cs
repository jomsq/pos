using Contracts.Inventory;

namespace Domain.Entities;

public class Supplier
{
    public Guid Id { get; set; }
    public string Name { get; set; } = "";
    public string? CategoriesNote { get; set; }
    public string? Phone { get; set; }
    public string? Email { get; set; }
    public string? DeliveryDays { get; set; }
    public string? PaymentTerms { get; set; }
    public string? Notes { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}

/// <summary>Quantities on PO lines are in purchase units (e.g. 4 box); QtyInBase is that unit's pack size.</summary>
public class PurchaseOrder
{
    public Guid Id { get; set; }

    /// <summary>PO-0233.</summary>
    public string Number { get; set; } = "";

    public Guid SupplierId { get; set; }
    public Supplier? Supplier { get; set; }
    public PoStatus Status { get; set; }
    public DateOnly? ExpectedDate { get; set; }
    public string? Note { get; set; }
    public decimal Total { get; set; }
    public DateTime CreatedAt { get; set; }
    public Guid CreatedById { get; set; }
    public AppUser? CreatedBy { get; set; }
    public DateTime? SentAt { get; set; }
    public DateTime? CancelledAt { get; set; }
    public DateTime UpdatedAt { get; set; }
    public List<PurchaseOrderLine> Lines { get; set; } = [];
}

public class PurchaseOrderLine
{
    public Guid Id { get; set; }
    public Guid PurchaseOrderId { get; set; }
    public int Position { get; set; }
    public Guid ProductId { get; set; }
    public Product? Product { get; set; }
    public string UnitName { get; set; } = "";
    public decimal QtyInBase { get; set; } = 1;
    public decimal OrderedQty { get; set; }
    public decimal ReceivedQty { get; set; }
    public decimal CostPerUnit { get; set; }
    public string? Note { get; set; }
}

public class StockReceipt
{
    public Guid Id { get; set; }

    /// <summary>RCV-0001.</summary>
    public string Number { get; set; } = "";

    public Guid SupplierId { get; set; }
    public Supplier? Supplier { get; set; }
    public Guid? PurchaseOrderId { get; set; }
    public PurchaseOrder? PurchaseOrder { get; set; }
    public string? SupplierInvoiceNo { get; set; }
    public DateOnly ReceivedDate { get; set; }
    public ReceiptStatus Status { get; set; }
    public decimal Total { get; set; }
    public DateTime CreatedAt { get; set; }
    public Guid CreatedById { get; set; }
    public AppUser? CreatedBy { get; set; }
    public DateTime? PostedAt { get; set; }
    public Guid? PostedById { get; set; }
    public DateTime UpdatedAt { get; set; }
    public List<StockReceiptLine> Lines { get; set; } = [];
}

public class StockReceiptLine
{
    public Guid Id { get; set; }
    public Guid StockReceiptId { get; set; }
    public int Position { get; set; }
    public Guid ProductId { get; set; }
    public Product? Product { get; set; }
    public Guid? PurchaseOrderLineId { get; set; }
    public string UnitName { get; set; } = "";
    public decimal QtyInBase { get; set; } = 1;
    public decimal OrderedQty { get; set; }
    public decimal ReceivedQty { get; set; }
    public decimal CostPerUnit { get; set; }
    public DateOnly? ExpiryDate { get; set; }
}

/// <summary>Stock of an expiry-tracked product received together. QtyRemaining never goes below zero.</summary>
public class Lot
{
    public Guid Id { get; set; }
    public Guid ProductId { get; set; }
    public Product? Product { get; set; }
    public Guid? StockReceiptId { get; set; }
    public StockReceipt? StockReceipt { get; set; }
    public DateOnly ReceivedDate { get; set; }
    public DateTime ReceivedAt { get; set; }
    public DateOnly? ExpiryDate { get; set; }
    public decimal QtyReceived { get; set; }
    public decimal QtyRemaining { get; set; }
    public decimal CostPerBase { get; set; }
    public LotFlag Flag { get; set; }
    public DateTime UpdatedAt { get; set; }
}

/// <summary>Qty is signed, in base units: negative removes stock.</summary>
public class StockAdjustment
{
    public Guid Id { get; set; }

    /// <summary>ADJ-0087.</summary>
    public string Number { get; set; } = "";

    public Guid ProductId { get; set; }
    public Product? Product { get; set; }
    public Guid? LotId { get; set; }
    public AdjustmentReason Reason { get; set; }
    public decimal Qty { get; set; }
    public decimal ValueAtCost { get; set; }
    public string? Note { get; set; }
    public DateTime CreatedAt { get; set; }
    public Guid CreatedById { get; set; }
    public AppUser? CreatedBy { get; set; }
    public Guid? ApprovedById { get; set; }
    public AppUser? ApprovedBy { get; set; }
    public Guid? ApprovalEventId { get; set; }
}

public class StockCount
{
    public Guid Id { get; set; }

    /// <summary>Shown as #12.</summary>
    public int Number { get; set; }

    public string Name { get; set; } = "";
    public StockCountStatus Status { get; set; }
    public Guid? CategoryId { get; set; }
    public DateTime StartedAt { get; set; }
    public Guid StartedById { get; set; }
    public AppUser? StartedBy { get; set; }
    public DateTime? PostedAt { get; set; }
    public Guid? PostedById { get; set; }
    public DateTime? CancelledAt { get; set; }
    public List<StockCountLine> Lines { get; set; } = [];
}

public class StockCountLine
{
    public Guid Id { get; set; }
    public Guid StockCountId { get; set; }
    public Guid ProductId { get; set; }
    public Product? Product { get; set; }
    public decimal SystemQtyAtStart { get; set; }
    public decimal? CountedQty { get; set; }
    public DateTime? CountedAt { get; set; }

    /// <summary>Set when the count is posted; live values are calculated before that.</summary>
    public decimal? ExpectedAtCount { get; set; }

    public decimal? Variance { get; set; }
    public decimal? VarianceValue { get; set; }
}

/// <summary>Gap-free document numbers (PO, RCV, ADJ, COUNT). Next is the number the next document gets.</summary>
public class DocumentSequence
{
    public string Key { get; set; } = "";
    public long Next { get; set; } = 1;
}
