namespace UI;

/// <summary>App routes, so links and redirects stay in one place.</summary>
public partial class Routes
{
    public const string Home = "/";
    public const string Login = "/login";
    public const string CounterLogin = "/counter/login";
    public const string CounterRegister = "/counter/register";
    public const string ShiftOpen = "/counter/shift/open";
    public const string ShiftClose = "/counter/shift/close";
    public const string Checkout = "/counter";
    public const string Pay = "/counter/pay";
    public const string Products = "/products";
    public const string ProductNew = "/products/new";
    public const string Settings = "/settings";
    public const string Inventory = "/inventory";
    public const string Labels = "/labels";
    public const string Suppliers = "/suppliers";
    public const string PurchaseOrderNew = "/suppliers/po/new";
    public const string CounterSales = "/counter/sales";
    public const string Reports = "/reports";
    public const string EServices = "/counter/services";
    public const string Wallets = "/wallets";
    public const string SettingsEServices = "/settings?tab=eservices";

    /// <summary>Close shift on the Z-reading (end of day) tab.</summary>
    public const string ShiftCloseEndOfDay = "/counter/shift/close?tab=z";

    public static string ReportsTab(string tab) => $"/reports?tab={tab}";

    public static string Receipt(Guid saleId) => $"/counter/receipt/{saleId}";

    public static string Product(Guid id) => $"/products/{id}";

    public static string InventoryTab(string tab) => $"/inventory?tab={tab}";

    /// <summary>Stock in, prefilled from the PO's remaining quantities.</summary>
    public static string ReceivePurchaseOrder(Guid poId) => $"/inventory?tab=in&po={poId}";

    public static string PurchaseOrder(Guid id) => $"/suppliers/po/{id}";

    public static string Supplier(Guid id) => $"/suppliers?supplierId={id}";

    public static string NewPurchaseOrder(Guid? supplierId, IEnumerable<Guid>? productIds = null)
    {
        var parts = new List<string>();
        if (supplierId is { } supplier)
        {
            parts.Add($"supplierId={supplier}");
        }

        var ids = productIds?.ToList() ?? [];
        if (ids.Count > 0)
        {
            parts.Add("productIds=" + string.Join(',', ids));
        }

        return PurchaseOrderNew + (parts.Count > 0 ? "?" + string.Join('&', parts) : "");
    }

    public static string LabelsFor(IEnumerable<Guid> productIds) => Labels + "?ids=" + string.Join(',', productIds);
}
