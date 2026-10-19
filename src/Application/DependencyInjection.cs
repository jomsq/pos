using Application.Approvals;
using Application.Auth;
using Application.Catalog;
using Application.Common;
using Application.EServices;
using Application.HeldSales;
using Application.Inventory;
using Application.Purchasing;
using Application.Reports;
using Application.Sales;
using Application.Settings;
using Application.Shifts;
using Application.Suppliers;
using Application.Terminals;
using Application.Users;
using FluentValidation;
using Microsoft.Extensions.DependencyInjection;

namespace Application;

public static class DependencyInjection
{
    public static IServiceCollection AddApplication(this IServiceCollection services)
    {
        services.AddSingleton(TimeProvider.System);
        services.AddValidatorsFromAssemblyContaining<SaveProductRequestValidator>(includeInternalTypes: true);

        services.AddScoped<PinChecker>();
        services.AddScoped<ITerminalResolver, TerminalResolver>();
        services.AddScoped<IPermissionService, PermissionService>();
        services.AddScoped<IApprovalService, ApprovalService>();
        services.AddScoped<IOfflineApprovals, OfflineApprovals>();
        services.AddScoped<ICatalogVersion, CatalogVersion>();
        services.AddScoped<IAuthService, AuthService>();
        services.AddScoped<ITerminalService, TerminalService>();
        services.AddScoped<ICategoryService, CategoryService>();
        services.AddScoped<ICustomerService, CustomerService>();
        services.AddScoped<IProductService, ProductService>();
        services.AddScoped<IShiftService, ShiftService>();
        services.AddScoped<IReceiptBuilder, ReceiptBuilder>();
        services.AddScoped<ISaleService, SaleService>();
        services.AddScoped<IHeldSaleService, HeldSaleService>();
        services.AddScoped<ISettingsService, SettingsService>();
        services.AddScoped<IUserService, UserService>();

        services.AddScoped<IDocumentNumbers, DocumentNumbers>();
        services.AddScoped<IStockLedger, StockLedger>();
        services.AddScoped<IStockApprovals, StockApprovals>();
        services.AddScoped<ISupplierService, SupplierService>();
        services.AddScoped<IPurchaseOrderService, PurchaseOrderService>();
        services.AddScoped<IStockReceiptService, StockReceiptService>();
        services.AddScoped<IStockAdjustmentService, StockAdjustmentService>();
        services.AddScoped<IStockCountService, StockCountService>();
        services.AddScoped<IStockMovementService, StockMovementService>();
        services.AddScoped<ILotService, LotService>();
        services.AddScoped<IInventorySummaryService, InventorySummaryService>();

        services.AddScoped<ISaleHistoryService, SaleHistoryService>();
        services.AddScoped<IRefundService, RefundService>();
        services.AddScoped<IPaidOutService, PaidOutService>();
        services.AddScoped<IZReadingService, ZReadingService>();
        services.AddScoped<IReportService, ReportService>();
        services.AddScoped<IProductImportService, ProductImportService>();

        services.AddScoped<IEServiceCatalogService, EServiceCatalogService>();
        services.AddScoped<IWalletService, WalletService>();
        services.AddScoped<IEServiceService, EServiceService>();

        services.AddScoped<Sync.ISyncService, Sync.SyncService>();
        return services;
    }
}
