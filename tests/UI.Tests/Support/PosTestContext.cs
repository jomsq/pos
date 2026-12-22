using System.Security.Claims;
using Bunit;
using Contracts.Auth;
using Contracts.Catalog;
using Contracts.Common;
using Contracts.EServices;
using Contracts.Inventory;
using Contracts.Reports;
using Contracts.Sales;
using Contracts.Settings;
using Contracts.Shifts;
using Contracts.Sync;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using UI.Platform;
using UI.Printing;
using UI.Services;
using UI.Services.Api;
using UI.Services.Auth;
using UI.Services.Counter;

namespace UI.Tests.Support;

/// <summary>bUnit context with the UI services, mocked API clients and mocked platform services.</summary>
public abstract class PosTestContext : BunitContext
{
    protected PosTestContext()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddLocalization();

        Catalog = Substitute.For<ICatalogClient>();
        Sales = Substitute.For<ISalesClient>();
        Approvals = Substitute.For<IApprovalClient>();
        Shifts = Substitute.For<IShiftClient>();
        Settings = Substitute.For<ISettingsClient>();
        Terminals = Substitute.For<ITerminalClient>();
        Auth = Substitute.For<IAuthClient>();
        Printer = Substitute.For<IReceiptPrinter>();
        Hotkeys = Substitute.For<IHotkeyService>();
        Network = Substitute.For<INetworkStatus>();
        Suppliers = Substitute.For<ISupplierClient>();
        Orders = Substitute.For<IPurchaseOrderClient>();
        Inventory = Substitute.For<IInventoryClient>();
        DocumentPrinter = Substitute.For<IDocumentPrinter>();
        Reports = Substitute.For<IReportClient>();
        Files = Substitute.For<IFileSaver>();
        AppInfo = Substitute.For<IAppInfo>();
        EServices = Substitute.For<IEServiceClient>();
        Sync = Substitute.For<ISyncService>();
        OfflineCapability = Substitute.For<IOfflineCapability>();
        OfflineSales = Substitute.For<IOfflineSales>();
        OfflineApprovals = Substitute.For<IOfflineApprovals>();
        OfflineCatalog = Substitute.For<IOfflineCatalog>();

        // Offline defaults: online-only host (the web app), nothing queued, catalog ready.
        OfflineCapability.IsOfflineCapable.Returns(false);
        OfflineApprovals.GetApproversAsync(default).ReturnsForAnyArgs(Task.FromResult<IReadOnlyList<ApprovalApprover>>([]));
        OfflineSales.GetHeldSalesAsync(default).ReturnsForAnyArgs(Task.FromResult<IReadOnlyList<HeldSaleDto>>([]));
        Sync.State.Returns(new SyncState(SyncPhase.Idle, 0, null, true, [], []));
        Sync.GetPendingAsync(default).ReturnsForAnyArgs(Task.FromResult<IReadOnlyList<PendingOp>>([]));

        Network.IsOnline.Returns(true);
        Hotkeys.RegisterAsync(default!, default!).ReturnsForAnyArgs(_ => new ValueTask<IAsyncDisposable>(Substitute.For<IAsyncDisposable>()));
        Printer.Capabilities.Returns(new PrinterCapabilities(false, false, false));
        Printer.PrintReceiptAsync(default!, default).ReturnsForAnyArgs(PrintResult.Ok);
        Printer.PrintTextAsync(default!, default!, default).ReturnsForAnyArgs(PrintResult.Ok);
        Printer.KickDrawerAsync(default!, default).ReturnsForAnyArgs(PrintResult.Ok);
        AppInfo.Version.Returns("1.0.0");
        AppInfo.PlatformName.Returns("Web");
        Printer.GetStatusAsync(default!, default).ReturnsForAnyArgs(PrinterStatus.Ok);

        Terminals.GetCurrentAsync(default).ReturnsForAnyArgs(ApiResult<TerminalDto>.Success(TestData.Terminal));
        Settings.GetStoreAsync(default).ReturnsForAnyArgs(ApiResult<StoreSettingsDto>.Success(TestData.Store));
        Settings.GetBrandingAsync(default).ReturnsForAnyArgs(ApiResult<StoreBrandingDto>.Success(new StoreBrandingDto(TestData.Store.StoreName)));
        Settings.GetPermissionsAsync(default).ReturnsForAnyArgs(ApiResult<IReadOnlyList<Contracts.Settings.PermissionDto>>.Success([]));
        Shifts.GetCurrentAsync(default).ReturnsForAnyArgs(ApiResult<ShiftDto>.Success(TestData.Shift));
        Sales.GetLastAsync(default).ReturnsForAnyArgs(ApiResult<Contracts.Sales.ReceiptDto>.Fail(ApiStatus.NoContent));

        // Phase 2 defaults: empty lists and a zero summary, so pages that load them render their empty states.
        Catalog.GetProductAsync(default, default).ReturnsForAnyArgs(ApiResult<ProductDto>.Fail(ApiStatus.NotFound));
        Catalog.GetByIdsAsync(default!, default).ReturnsForAnyArgs(ApiResult<IReadOnlyList<LabelProductDto>>.Success([]));
        Suppliers.GetSuppliersAsync(default, default).ReturnsForAnyArgs(ApiResult<IReadOnlyList<SupplierDto>>.Success([]));
        Orders.GetSummaryAsync(default).ReturnsForAnyArgs(ApiResult<PurchasingSummaryDto>.Success(new PurchasingSummaryDto(0, 0, 0)));
        Orders.GetOrdersAsync(default!, default).ReturnsForAnyArgs(ApiResult<PagedResult<PurchaseOrderListItemDto>>.Success(new([], 0, 1, 20)));
        Orders.GetSuggestionsAsync(default, default).ReturnsForAnyArgs(ApiResult<IReadOnlyList<PoSuggestionDto>>.Success([]));
        Inventory.GetSummaryAsync(default).ReturnsForAnyArgs(ApiResult<InventorySummaryDto>.Success(new InventorySummaryDto(0, 0, 0, 0, 0, 0)));
        Inventory.GetReceiptsAsync(default, default, default, default).ReturnsForAnyArgs(ApiResult<PagedResult<StockReceiptDto>>.Success(new([], 0, 1, 10)));
        Inventory.GetAdjustmentsAsync(default, default, default, default).ReturnsForAnyArgs(ApiResult<PagedResult<StockAdjustmentDto>>.Success(new([], 0, 1, 20)));
        Inventory.GetCountsAsync(default, default).ReturnsForAnyArgs(ApiResult<IReadOnlyList<StockCountListItemDto>>.Success([]));
        Inventory.GetExpiryAsync(default).ReturnsForAnyArgs(ApiResult<ExpirySummaryDto>.Success(new ExpirySummaryDto([], [])));
        DocumentPrinter.PrintHtmlAsync(default!, default, default).ReturnsForAnyArgs(PrintResult.Ok);

        // Phase 3 defaults: empty history and readings, no suggestions, files save.
        Sales.GetSalesAsync(default!, default).ReturnsForAnyArgs(ApiResult<PagedResult<SaleListItemDto>>.Success(new([], 0, 1, 25)));
        Shifts.GetPaidOutsAsync(default, default).ReturnsForAnyArgs(ApiResult<IReadOnlyList<PaidOutDto>>.Success([]));
        Shifts.GetZReadingsAsync(default, default, default, default).ReturnsForAnyArgs(ApiResult<PagedResult<ZReadingListItemDto>>.Success(new([], 0, 1, 20)));
        Shifts.PreviewZReadingAsync(default, default).ReturnsForAnyArgs(ApiResult<ZReadingDto>.Fail(ApiStatus.NotFound));
        Catalog.SuggestAsync(default!, default).ReturnsForAnyArgs(ApiResult<IReadOnlyList<CounterProductDto>>.Success([]));
        Terminals.ListAsync(default).ReturnsForAnyArgs(ApiResult<IReadOnlyList<TerminalDto>>.Success([TestData.Terminal]));
        Settings.GetUsersAsync(default).ReturnsForAnyArgs(ApiResult<IReadOnlyList<UserDto>>.Fail(ApiStatus.Forbidden));
        Reports.GetSalesAsync(default!, default).ReturnsForAnyArgs(ApiResult<SalesReportDto>.Fail(ApiStatus.Error));
        Files.SaveAsync(default!, default!, default!, default).ReturnsForAnyArgs(FileSaveResult.Ok);

        // Phase 4 defaults: the design's wallets and drawer, default settings, the seeded billers and promos.
        EServices.GetTodayAsync(default).ReturnsForAnyArgs(ApiResult<EServiceTodayDto>.Success(Phase4Data.Today()));
        EServices.GetSettingsAsync(default).ReturnsForAnyArgs(ApiResult<EServiceSettingsDto>.Success(new EServiceSettingsDto { StoreGCashNumber = "09170004821" }));
        EServices.GetBillersAsync(default, default).ReturnsForAnyArgs(ApiResult<IReadOnlyList<BillerDto>>.Success(Phase4Data.Billers));
        EServices.GetLoadPromosAsync(default, default).ReturnsForAnyArgs(ApiResult<IReadOnlyList<LoadPromoDto>>.Success(Phase4Data.Promos));
        EServices.GetWalletsAsync(default).ReturnsForAnyArgs(ApiResult<IReadOnlyList<WalletDto>>.Success(Phase4Data.Today().Wallets));
        EServices.GetMovementsAsync(default, default, default, default).ReturnsForAnyArgs(ApiResult<PagedResult<WalletMovementDto>>.Success(new([], 0, 1, 20)));

        var hardware = Substitute.For<IHardwareStatus>();
        hardware.GetAsync(default!, default).ReturnsForAnyArgs(Task.FromResult<IReadOnlyList<HardwareItem>>([]));

        Services.AddSingleton(Catalog);
        Services.AddSingleton(Sales);
        Services.AddSingleton(Approvals);
        Services.AddSingleton(Shifts);
        Services.AddSingleton(Settings);
        Services.AddSingleton(Terminals);
        Services.AddSingleton(Auth);
        Services.AddSingleton(Printer);
        Services.AddSingleton(Hotkeys);
        Services.AddSingleton(Network);
        Services.AddSingleton(Suppliers);
        Services.AddSingleton(Orders);
        Services.AddSingleton(Inventory);
        Services.AddSingleton(DocumentPrinter);
        Services.AddSingleton(Reports);
        Services.AddSingleton(Files);
        Services.AddSingleton(AppInfo);
        Services.AddSingleton(EServices);
        Services.AddSingleton(Sync);
        Services.AddSingleton(OfflineCapability);
        // IOfflineSales is deliberately not registered by default; tests opt in with MakeOfflineCapable().
        Services.AddSingleton(hardware);
        Services.AddSingleton(Substitute.For<IPreferences>());
        Services.AddSingleton(Substitute.For<ITokenStore>());
        Services.AddSingleton(Substitute.For<ITerminalStore>());
        Services.AddSingleton(Substitute.For<IHttpClientFactory>());

        Services.AddSingleton<ApiHealth>();
        // Never probes: tests drive ApiHealth themselves.
        Services.AddSingleton(sp => new ApiReconnector(sp.GetRequiredService<ApiHealth>(), _ => Task.FromResult(false), Timeout.InfiniteTimeSpan));
        Services.AddSingleton<TokenService>();
        Services.AddScoped<CounterSession>();
        Services.AddScoped<CartState>();
        Services.AddScoped<ConnectionState>();
        Services.AddScoped<ThemeState>();
        Services.AddScoped<StoreBrand>();
        Services.AddScoped<ReceiptLayout>();
        Services.AddScoped<ReceiptPrinting>();
        Services.AddScoped<AuthSession>();
        Services.AddScoped<AccessState>();
        Services.AddScoped<InventoryState>();
        Services.AddScoped<DocumentLayout>();
    }

    protected ICatalogClient Catalog { get; }

    protected ISalesClient Sales { get; }

    protected IApprovalClient Approvals { get; }

    protected IShiftClient Shifts { get; }

    protected ISettingsClient Settings { get; }

    protected ITerminalClient Terminals { get; }

    protected IAuthClient Auth { get; }

    protected IReceiptPrinter Printer { get; }

    protected IHotkeyService Hotkeys { get; }

    protected INetworkStatus Network { get; }

    protected ISupplierClient Suppliers { get; }

    protected IPurchaseOrderClient Orders { get; }

    protected IInventoryClient Inventory { get; }

    protected IDocumentPrinter DocumentPrinter { get; }

    protected IReportClient Reports { get; }

    protected IFileSaver Files { get; }

    protected IAppInfo AppInfo { get; }

    protected IEServiceClient EServices { get; }

    protected ISyncService Sync { get; }

    protected IOfflineCapability OfflineCapability { get; }

    protected IOfflineSales OfflineSales { get; }

    protected IOfflineApprovals OfflineApprovals { get; }

    protected IOfflineCatalog OfflineCatalog { get; }

    protected CartState Cart => Services.GetRequiredService<CartState>();

    /// <summary>Turns the test host into an offline-capable desktop counter with a stubbed <see cref="IOfflineSales"/>.</summary>
    protected void MakeOfflineCapable(SyncState? state = null)
    {
        OfflineCapability.IsOfflineCapable.Returns(true);
        if (state is not null)
        {
            Sync.State.Returns(state);
        }

        Services.AddSingleton(OfflineSales);
        Services.AddSingleton(OfflineApprovals);
        Services.AddSingleton(OfflineCatalog);
    }

    /// <summary>Signed in at the counter with a PIN (has the terminal_id claim).</summary>
    protected void SignInAtCounter(string role = "Cashier")
    {
        var auth = AddAuthorization();
        auth.SetAuthorized("Ana R.");
        auth.SetClaims(
            new Claim(JwtClaims.Subject, TestData.CashierId.ToString()),
            new Claim(JwtClaims.Name, "Ana R."),
            new Claim(JwtClaims.Role, role),
            new Claim(JwtClaims.TerminalId, TestData.TerminalId.ToString()));
    }

    /// <summary>Signed in to the back office.</summary>
    protected void SignInBackOffice(string role = "Owner", string name = "Owner")
    {
        var auth = AddAuthorization();
        auth.SetAuthorized(name);
        auth.SetRoles(role);
        auth.SetClaims(new Claim(JwtClaims.Subject, Guid.NewGuid().ToString()), new Claim(JwtClaims.Name, name), new Claim(JwtClaims.Role, role));
    }

    /// <summary>The Settings matrix as the API returns it.</summary>
    protected void SetPermissions(params PermissionDto[] permissions) =>
        Settings.GetPermissionsAsync(default).ReturnsForAnyArgs(ApiResult<IReadOnlyList<PermissionDto>>.Success(permissions));

    protected void FillDesignCart()
    {
        foreach (var (product, qty) in TestData.DesignCart)
        {
            Cart.Add(product, qty);
        }
    }
}
