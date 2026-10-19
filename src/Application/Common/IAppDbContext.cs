using Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;

namespace Application.Common;

public interface IAppDbContext
{
    DbSet<AppUser> Users { get; }
    DbSet<RefreshToken> RefreshTokens { get; }
    DbSet<RolePermission> RolePermissions { get; }
    DbSet<ApprovalEvent> ApprovalEvents { get; }
    DbSet<SyncOpLog> SyncOpLogs { get; }
    DbSet<Terminal> Terminals { get; }
    DbSet<StoreSettings> StoreSettings { get; }
    DbSet<Category> Categories { get; }
    DbSet<Product> Products { get; }
    DbSet<ProductUnit> ProductUnits { get; }
    DbSet<PriceTier> PriceTiers { get; }
    DbSet<Customer> Customers { get; }
    DbSet<StockMovement> StockMovements { get; }
    DbSet<Shift> Shifts { get; }
    DbSet<ShiftCashCount> ShiftCashCounts { get; }
    DbSet<Sale> Sales { get; }
    DbSet<SaleLine> SaleLines { get; }
    DbSet<Payment> Payments { get; }
    DbSet<VoidedLine> VoidedLines { get; }
    DbSet<HeldSale> HeldSales { get; }
    DbSet<HeldSaleLine> HeldSaleLines { get; }
    DbSet<Supplier> Suppliers { get; }
    DbSet<PurchaseOrder> PurchaseOrders { get; }
    DbSet<PurchaseOrderLine> PurchaseOrderLines { get; }
    DbSet<StockReceipt> StockReceipts { get; }
    DbSet<StockReceiptLine> StockReceiptLines { get; }
    DbSet<Lot> Lots { get; }
    DbSet<StockAdjustment> StockAdjustments { get; }
    DbSet<StockCount> StockCounts { get; }
    DbSet<StockCountLine> StockCountLines { get; }
    DbSet<DocumentSequence> DocumentSequences { get; }
    DbSet<Refund> Refunds { get; }
    DbSet<RefundLine> RefundLines { get; }
    DbSet<PaidOut> PaidOuts { get; }
    DbSet<ZReading> ZReadings { get; }
    DbSet<ZReadingMethod> ZReadingMethods { get; }
    DbSet<EServiceSettings> EServiceSettings { get; }
    DbSet<Wallet> Wallets { get; }
    DbSet<WalletMovement> WalletMovements { get; }
    DbSet<EServiceTransaction> EServiceTransactions { get; }
    DbSet<Biller> Billers { get; }
    DbSet<LoadPromo> LoadPromos { get; }

    DatabaseFacade Database { get; }

    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);
}
