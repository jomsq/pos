using Contracts.Common;
using Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Infrastructure.Persistence.Configurations;

internal static class Precision
{
    public static PropertyBuilder<decimal> Qty(this PropertyBuilder<decimal> p) => p.HasPrecision(12, 3);
    public static PropertyBuilder<decimal?> Qty(this PropertyBuilder<decimal?> p) => p.HasPrecision(12, 3);
    public static PropertyBuilder<decimal> Rate(this PropertyBuilder<decimal> p) => p.HasPrecision(5, 4);

    /// <summary>Cost per base unit: CostMath keeps 4 decimals for weighted averages.</summary>
    public static PropertyBuilder<decimal> Cost(this PropertyBuilder<decimal> p) => p.HasPrecision(14, 4);
}

internal sealed class AppUserConfiguration : IEntityTypeConfiguration<AppUser>
{
    public void Configure(EntityTypeBuilder<AppUser> b)
    {
        b.Property(x => x.DisplayName).HasMaxLength(60).IsRequired();
        b.Property(x => x.Initials).HasMaxLength(4).IsRequired();
        b.Property(x => x.PinHash).HasMaxLength(200);
        b.HasIndex(x => x.Role);
    }
}

internal sealed class RefreshTokenConfiguration : IEntityTypeConfiguration<RefreshToken>
{
    public void Configure(EntityTypeBuilder<RefreshToken> b)
    {
        b.ToTable("refresh_tokens");
        b.Property(x => x.TokenHash).HasMaxLength(64).IsRequired();
        b.HasIndex(x => x.TokenHash).IsUnique();
        b.HasIndex(x => x.UserId);
        b.HasIndex(x => x.ReplacedById);
        b.HasIndex(x => x.TerminalId);
        b.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        b.HasOne<RefreshToken>().WithMany().HasForeignKey(x => x.ReplacedById).OnDelete(DeleteBehavior.SetNull);
        b.HasOne<Terminal>().WithMany().HasForeignKey(x => x.TerminalId).OnDelete(DeleteBehavior.SetNull);
    }
}

internal sealed class RolePermissionConfiguration : IEntityTypeConfiguration<RolePermission>
{
    public void Configure(EntityTypeBuilder<RolePermission> b)
    {
        b.ToTable("role_permissions");
        b.HasIndex(x => new { x.Role, x.Key }).IsUnique();
    }
}

internal sealed class ApprovalEventConfiguration : IEntityTypeConfiguration<ApprovalEvent>
{
    public void Configure(EntityTypeBuilder<ApprovalEvent> b)
    {
        b.ToTable("approval_events");
        b.Property(x => x.Reason).HasMaxLength(200);
        b.Property(x => x.Context).HasMaxLength(500);
        b.Property(x => x.TokenHash).HasMaxLength(64).IsRequired();
        b.HasIndex(x => x.TokenHash).IsUnique();
        b.HasIndex(x => x.CashierId);
        b.HasIndex(x => x.ApproverId);
        b.HasIndex(x => x.TerminalId);
        b.HasIndex(x => x.SaleId);
        b.HasIndex(x => x.CreatedAt);
        b.HasOne<AppUser>().WithMany().HasForeignKey(x => x.CashierId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.Approver).WithMany().HasForeignKey(x => x.ApproverId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Terminal>().WithMany().HasForeignKey(x => x.TerminalId).OnDelete(DeleteBehavior.SetNull);
    }
}

internal sealed class SyncOpLogConfiguration : IEntityTypeConfiguration<SyncOpLog>
{
    public void Configure(EntityTypeBuilder<SyncOpLog> b)
    {
        b.ToTable("sync_op_log");
        b.HasKey(x => x.ClientId);
        b.Property(x => x.ClientId).ValueGeneratedNever();
        b.Property(x => x.Kind).HasMaxLength(30).IsRequired();
        b.Property(x => x.Status).HasMaxLength(20).IsRequired();
        b.Property(x => x.Message).HasMaxLength(500);
        b.Property(x => x.SiNo).HasMaxLength(20);
        b.HasIndex(x => x.TerminalId);
    }
}

internal sealed class TerminalConfiguration : IEntityTypeConfiguration<Terminal>
{
    public void Configure(EntityTypeBuilder<Terminal> b)
    {
        b.ToTable("terminals");
        b.Property(x => x.Code).HasMaxLength(10).IsRequired();
        b.Property(x => x.Name).HasMaxLength(80).IsRequired();
        b.Property(x => x.KeyHash).HasMaxLength(64);
        b.Property(x => x.MachineId).HasMaxLength(40);
        b.Property(x => x.SerialNo).HasMaxLength(40);
        b.Property(x => x.PtuNo).HasMaxLength(40);
        b.Property(x => x.PrinterName).HasMaxLength(200);
        b.HasIndex(x => x.Code).IsUnique();
        b.HasIndex(x => x.KeyHash).IsUnique();
        b.Property(x => x.AccumulatedSales).HasPrecision(16, 2);
    }
}

internal sealed class StoreSettingsConfiguration : IEntityTypeConfiguration<StoreSettings>
{
    public void Configure(EntityTypeBuilder<StoreSettings> b)
    {
        b.ToTable("store_settings");
        b.Property(x => x.StoreName).HasMaxLength(120).IsRequired();
        b.Property(x => x.OperatorName).HasMaxLength(120);
        b.Property(x => x.Address).HasMaxLength(250);
        b.Property(x => x.VatRegTin).HasMaxLength(30);
        b.Property(x => x.PosProviderName).HasMaxLength(120);
        b.Property(x => x.AccreditationNo).HasMaxLength(60);
        b.Property(x => x.ReceiptFooter).HasMaxLength(200);
        b.Property(x => x.VatRate).Rate();
        b.Property(x => x.ScPwdRate).Rate();
        b.Property(x => x.BnpcRate).Rate();
        b.Property(x => x.ManagerManualDiscountMax).Rate();
        b.Property(x => x.MarginWarnFloor).Rate();
    }
}

internal sealed class CategoryConfiguration : IEntityTypeConfiguration<Category>
{
    public void Configure(EntityTypeBuilder<Category> b)
    {
        b.ToTable("categories");
        b.Property(x => x.Name).HasMaxLength(60).IsRequired();
        b.HasIndex(x => x.Name).IsUnique();
    }
}

internal sealed class ProductConfiguration : IEntityTypeConfiguration<Product>
{
    public void Configure(EntityTypeBuilder<Product> b)
    {
        b.ToTable("products");
        b.Property(x => x.Name).HasMaxLength(120).IsRequired();
        b.Property(x => x.Sku).HasMaxLength(40).IsRequired();
        b.Property(x => x.Barcode).HasMaxLength(14);
        b.Property(x => x.BaseUnit).HasMaxLength(20).IsRequired();
        b.Property(x => x.ReorderLevel).Qty();
        b.Property(x => x.ReorderQty).Qty();
        b.Property(x => x.StockOnHand).Qty();
        b.Property(x => x.CostPrice).Cost();
        b.HasIndex(x => x.Sku).IsUnique();
        b.HasIndex(x => x.Barcode).IsUnique();
        b.HasIndex(x => x.Name);
        b.HasIndex(x => x.Name, "ix_products_name_trgm").HasMethod("gin").HasOperators("gin_trgm_ops")
            .HasDatabaseName("ix_products_name_trgm");
        b.HasIndex(x => x.CategoryId);
        b.HasIndex(x => x.PreferredSupplierId);
        b.HasIndex(x => x.CatalogVersion);
        b.HasOne(x => x.Category).WithMany().HasForeignKey(x => x.CategoryId).OnDelete(DeleteBehavior.SetNull);
        b.HasOne(x => x.PreferredSupplier).WithMany().HasForeignKey(x => x.PreferredSupplierId).OnDelete(DeleteBehavior.SetNull);
        b.HasMany(x => x.Units).WithOne().HasForeignKey(x => x.ProductId).OnDelete(DeleteBehavior.Cascade);
        b.HasMany(x => x.Tiers).WithOne().HasForeignKey(x => x.ProductId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class ProductUnitConfiguration : IEntityTypeConfiguration<ProductUnit>
{
    public void Configure(EntityTypeBuilder<ProductUnit> b)
    {
        b.ToTable("product_units");
        b.Property(x => x.Name).HasMaxLength(40).IsRequired();
        b.Property(x => x.Barcode).HasMaxLength(14);
        b.Property(x => x.QtyInBase).Qty();
        b.HasIndex(x => x.ProductId);
        b.HasIndex(x => x.Barcode).IsUnique();
    }
}

internal sealed class PriceTierConfiguration : IEntityTypeConfiguration<PriceTier>
{
    public void Configure(EntityTypeBuilder<PriceTier> b)
    {
        b.ToTable("price_tiers", t => t.HasCheckConstraint("ck_price_tiers_position", "position BETWEEN 1 AND 5"));
        b.Property(x => x.Name).HasMaxLength(60).IsRequired();
        b.Property(x => x.MinQty).Qty();
        b.HasIndex(x => new { x.ProductId, x.Position }).IsUnique();
    }
}

internal sealed class CustomerConfiguration : IEntityTypeConfiguration<Customer>
{
    public void Configure(EntityTypeBuilder<Customer> b)
    {
        b.ToTable("customers");
        b.Property(x => x.Name).HasMaxLength(120).IsRequired();
        b.HasIndex(x => x.Name);
        b.HasIndex(x => x.Type);
    }
}

internal sealed class StockMovementConfiguration : IEntityTypeConfiguration<StockMovement>
{
    public void Configure(EntityTypeBuilder<StockMovement> b)
    {
        b.ToTable("stock_movements");
        b.Property(x => x.RefType).HasMaxLength(30).IsRequired();
        b.Property(x => x.RefNo).HasMaxLength(40).IsRequired();
        b.Property(x => x.QtyIn).Qty();
        b.Property(x => x.QtyOut).Qty();
        b.Property(x => x.BalanceAfter).Qty();
        b.HasIndex(x => new { x.ProductId, x.CreatedAt });
        b.HasIndex(x => x.CreatedAt);
        b.HasIndex(x => x.RefId);
        b.HasIndex(x => x.UserId);
        b.HasOne<Product>().WithMany().HasForeignKey(x => x.ProductId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<AppUser>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.SetNull);
    }
}

internal sealed class ShiftConfiguration : IEntityTypeConfiguration<Shift>
{
    public void Configure(EntityTypeBuilder<Shift> b)
    {
        b.ToTable("shifts");
        b.Property(x => x.Note).HasMaxLength(500);
        b.HasIndex(x => new { x.TerminalId, x.Number }).IsUnique();
        // At most one open shift per terminal.
        b.HasIndex(x => x.TerminalId).IsUnique().HasFilter($"status = '{nameof(ShiftStatus.Open)}'")
            .HasDatabaseName("ix_shifts_terminal_id_open");
        b.HasIndex(x => x.CashierId);
        b.HasIndex(x => x.ClosedById);
        b.HasIndex(x => x.ApprovedById);
        b.HasOne(x => x.Terminal).WithMany().HasForeignKey(x => x.TerminalId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.Cashier).WithMany().HasForeignKey(x => x.CashierId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.ClosedBy).WithMany().HasForeignKey(x => x.ClosedById).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<AppUser>().WithMany().HasForeignKey(x => x.ApprovedById).OnDelete(DeleteBehavior.Restrict);
        b.HasMany(x => x.CashCounts).WithOne().HasForeignKey(x => x.ShiftId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class ShiftCashCountConfiguration : IEntityTypeConfiguration<ShiftCashCount>
{
    public void Configure(EntityTypeBuilder<ShiftCashCount> b)
    {
        b.ToTable("shift_cash_counts");
        b.HasIndex(x => x.ShiftId);
    }
}

internal sealed class SaleConfiguration : IEntityTypeConfiguration<Sale>
{
    public void Configure(EntityTypeBuilder<Sale> b)
    {
        b.ToTable("sales");
        b.Property(x => x.Id).ValueGeneratedNever();
        b.Property(x => x.DiscountRate).Rate();
        b.Property(x => x.DiscountIdNumber).HasMaxLength(40);
        b.Property(x => x.DiscountIdName).HasMaxLength(120);
        b.Property(x => x.VatRate).Rate();
        b.Property(x => x.UnitCount).Qty();
        b.HasIndex(x => new { x.TerminalId, x.SiNumber }).IsUnique();
        b.HasIndex(x => x.ShiftId);
        b.HasIndex(x => x.CashierId);
        b.HasIndex(x => x.CustomerId);
        b.HasIndex(x => x.DiscountApprovalEventId);
        b.HasIndex(x => x.CreatedAt);
        b.HasOne<Shift>().WithMany().HasForeignKey(x => x.ShiftId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.Terminal).WithMany().HasForeignKey(x => x.TerminalId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.Cashier).WithMany().HasForeignKey(x => x.CashierId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.Customer).WithMany().HasForeignKey(x => x.CustomerId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<ApprovalEvent>().WithMany().HasForeignKey(x => x.DiscountApprovalEventId).OnDelete(DeleteBehavior.Restrict);
        b.HasMany(x => x.Lines).WithOne().HasForeignKey(x => x.SaleId).OnDelete(DeleteBehavior.Cascade);
        b.HasMany(x => x.Payments).WithOne().HasForeignKey(x => x.SaleId).OnDelete(DeleteBehavior.Cascade);
        b.HasMany(x => x.VoidedLines).WithOne().HasForeignKey(x => x.SaleId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class SaleLineConfiguration : IEntityTypeConfiguration<SaleLine>
{
    public void Configure(EntityTypeBuilder<SaleLine> b)
    {
        b.ToTable("sale_lines");
        b.Property(x => x.NameSnapshot).HasMaxLength(120).IsRequired();
        b.Property(x => x.Unit).HasMaxLength(20).IsRequired();
        b.Property(x => x.TierName).HasMaxLength(60);
        b.Property(x => x.Qty).Qty();
        b.Property(x => x.UnitCost).Cost();
        b.HasIndex(x => x.SaleId);
        b.HasIndex(x => x.ProductId);
        b.HasOne<Product>().WithMany().HasForeignKey(x => x.ProductId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class PaymentConfiguration : IEntityTypeConfiguration<Payment>
{
    public void Configure(EntityTypeBuilder<Payment> b)
    {
        b.ToTable("payments");
        b.Property(x => x.ReferenceNo).HasMaxLength(40);
        b.Property(x => x.ApprovalCode).HasMaxLength(20);
        b.Property(x => x.CardLast4).HasMaxLength(4);
        b.HasIndex(x => x.SaleId);
        // An e-wallet reference can only pay one sale.
        b.HasIndex(x => new { x.Method, x.ReferenceNo }).IsUnique()
            .HasFilter($"reference_no IS NOT NULL AND method IN ('{nameof(PaymentMethod.GCash)}', '{nameof(PaymentMethod.Maya)}')");
    }
}

internal sealed class VoidedLineConfiguration : IEntityTypeConfiguration<VoidedLine>
{
    public void Configure(EntityTypeBuilder<VoidedLine> b)
    {
        b.ToTable("voided_lines");
        b.Property(x => x.NameSnapshot).HasMaxLength(120);
        b.Property(x => x.Reason).HasMaxLength(80).IsRequired();
        b.Property(x => x.Qty).Qty();
        b.HasIndex(x => x.SaleId);
        b.HasIndex(x => x.ProductId);
        b.HasIndex(x => x.ApprovalEventId);
        b.HasOne<Product>().WithMany().HasForeignKey(x => x.ProductId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<ApprovalEvent>().WithMany().HasForeignKey(x => x.ApprovalEventId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class HeldSaleConfiguration : IEntityTypeConfiguration<HeldSale>
{
    public void Configure(EntityTypeBuilder<HeldSale> b)
    {
        b.ToTable("held_sales");
        b.Property(x => x.Id).ValueGeneratedNever();
        b.Property(x => x.Code).HasMaxLength(10).IsRequired();
        b.Property(x => x.Note).HasMaxLength(200);
        b.HasIndex(x => new { x.ShiftId, x.Code }).IsUnique();
        b.HasIndex(x => x.UserId);
        b.HasIndex(x => x.CustomerId);
        b.HasOne<Shift>().WithMany().HasForeignKey(x => x.ShiftId).OnDelete(DeleteBehavior.Cascade);
        b.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.Customer).WithMany().HasForeignKey(x => x.CustomerId).OnDelete(DeleteBehavior.SetNull);
        b.HasMany(x => x.Lines).WithOne().HasForeignKey(x => x.HeldSaleId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class HeldSaleLineConfiguration : IEntityTypeConfiguration<HeldSaleLine>
{
    public void Configure(EntityTypeBuilder<HeldSaleLine> b)
    {
        b.ToTable("held_sale_lines");
        b.Property(x => x.Qty).Qty();
        b.Property(x => x.TierOverride).HasMaxLength(60);
        b.HasIndex(x => x.HeldSaleId);
        b.HasIndex(x => x.ProductId);
        b.HasOne<Product>().WithMany().HasForeignKey(x => x.ProductId).OnDelete(DeleteBehavior.Cascade);
    }
}
