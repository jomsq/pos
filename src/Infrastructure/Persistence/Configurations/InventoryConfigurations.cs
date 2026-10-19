using Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Infrastructure.Persistence.Configurations;

internal sealed class SupplierConfiguration : IEntityTypeConfiguration<Supplier>
{
    public void Configure(EntityTypeBuilder<Supplier> b)
    {
        b.ToTable("suppliers");
        b.Property(x => x.Name).HasMaxLength(120).IsRequired();
        b.Property(x => x.CategoriesNote).HasMaxLength(200);
        b.Property(x => x.Phone).HasMaxLength(40);
        b.Property(x => x.Email).HasMaxLength(200);
        b.Property(x => x.DeliveryDays).HasMaxLength(60);
        b.Property(x => x.PaymentTerms).HasMaxLength(60);
        b.Property(x => x.Notes).HasMaxLength(500);
        b.HasIndex(x => x.Name).IsUnique();
    }
}

internal sealed class PurchaseOrderConfiguration : IEntityTypeConfiguration<PurchaseOrder>
{
    public void Configure(EntityTypeBuilder<PurchaseOrder> b)
    {
        b.ToTable("purchase_orders");
        b.Property(x => x.Number).HasMaxLength(20).IsRequired();
        b.Property(x => x.Note).HasMaxLength(500);
        b.HasIndex(x => x.Number).IsUnique();
        b.HasIndex(x => x.SupplierId);
        b.HasIndex(x => x.CreatedById);
        b.HasIndex(x => x.Status);
        b.HasIndex(x => x.CreatedAt);
        b.HasOne(x => x.Supplier).WithMany().HasForeignKey(x => x.SupplierId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.CreatedBy).WithMany().HasForeignKey(x => x.CreatedById).OnDelete(DeleteBehavior.Restrict);
        b.HasMany(x => x.Lines).WithOne().HasForeignKey(x => x.PurchaseOrderId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class PurchaseOrderLineConfiguration : IEntityTypeConfiguration<PurchaseOrderLine>
{
    public void Configure(EntityTypeBuilder<PurchaseOrderLine> b)
    {
        b.ToTable("purchase_order_lines");
        b.Property(x => x.UnitName).HasMaxLength(20).IsRequired();
        b.Property(x => x.Note).HasMaxLength(120);
        b.Property(x => x.QtyInBase).Qty();
        b.Property(x => x.OrderedQty).Qty();
        b.Property(x => x.ReceivedQty).Qty();
        b.HasIndex(x => x.PurchaseOrderId);
        b.HasIndex(x => x.ProductId);
        b.HasOne(x => x.Product).WithMany().HasForeignKey(x => x.ProductId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class StockReceiptConfiguration : IEntityTypeConfiguration<StockReceipt>
{
    public void Configure(EntityTypeBuilder<StockReceipt> b)
    {
        b.ToTable("stock_receipts");
        b.Property(x => x.Number).HasMaxLength(20).IsRequired();
        b.Property(x => x.SupplierInvoiceNo).HasMaxLength(60);
        b.HasIndex(x => x.Number).IsUnique();
        b.HasIndex(x => x.SupplierId);
        b.HasIndex(x => x.PurchaseOrderId);
        b.HasIndex(x => x.CreatedById);
        b.HasIndex(x => x.PostedById);
        b.HasIndex(x => x.Status);
        b.HasIndex(x => x.CreatedAt);
        b.HasOne(x => x.Supplier).WithMany().HasForeignKey(x => x.SupplierId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.PurchaseOrder).WithMany().HasForeignKey(x => x.PurchaseOrderId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.CreatedBy).WithMany().HasForeignKey(x => x.CreatedById).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<AppUser>().WithMany().HasForeignKey(x => x.PostedById).OnDelete(DeleteBehavior.Restrict);
        b.HasMany(x => x.Lines).WithOne().HasForeignKey(x => x.StockReceiptId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class StockReceiptLineConfiguration : IEntityTypeConfiguration<StockReceiptLine>
{
    public void Configure(EntityTypeBuilder<StockReceiptLine> b)
    {
        b.ToTable("stock_receipt_lines");
        b.Property(x => x.UnitName).HasMaxLength(20).IsRequired();
        b.Property(x => x.QtyInBase).Qty();
        b.Property(x => x.OrderedQty).Qty();
        b.Property(x => x.ReceivedQty).Qty();
        b.HasIndex(x => x.StockReceiptId);
        b.HasIndex(x => x.ProductId);
        b.HasIndex(x => x.PurchaseOrderLineId);
        b.HasOne(x => x.Product).WithMany().HasForeignKey(x => x.ProductId).OnDelete(DeleteBehavior.Restrict);
        // Draft PO lines are replaced on edit; a draft receipt then just loses the link.
        b.HasOne<PurchaseOrderLine>().WithMany().HasForeignKey(x => x.PurchaseOrderLineId).OnDelete(DeleteBehavior.SetNull);
    }
}

internal sealed class LotConfiguration : IEntityTypeConfiguration<Lot>
{
    public void Configure(EntityTypeBuilder<Lot> b)
    {
        b.ToTable("lots", t => t.HasCheckConstraint("ck_lots_qty_remaining", "qty_remaining >= 0"));
        b.Property(x => x.QtyReceived).Qty();
        b.Property(x => x.QtyRemaining).Qty();
        b.Property(x => x.CostPerBase).Cost();
        b.HasIndex(x => x.ProductId);
        b.HasIndex(x => x.StockReceiptId);
        // First-expiry-first-out lookups and the expiry list only care about lots with stock left.
        b.HasIndex(x => new { x.ProductId, x.ExpiryDate }).HasFilter("qty_remaining > 0")
            .HasDatabaseName("ix_lots_product_id_expiry_date_open");
        b.HasIndex(x => x.ExpiryDate).HasFilter("qty_remaining > 0").HasDatabaseName("ix_lots_expiry_date_open");
        b.HasOne(x => x.Product).WithMany().HasForeignKey(x => x.ProductId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.StockReceipt).WithMany().HasForeignKey(x => x.StockReceiptId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class StockAdjustmentConfiguration : IEntityTypeConfiguration<StockAdjustment>
{
    public void Configure(EntityTypeBuilder<StockAdjustment> b)
    {
        b.ToTable("stock_adjustments");
        b.Property(x => x.Number).HasMaxLength(20).IsRequired();
        b.Property(x => x.Note).HasMaxLength(300);
        b.Property(x => x.Qty).Qty();
        b.HasIndex(x => x.Number).IsUnique();
        b.HasIndex(x => x.ProductId);
        b.HasIndex(x => x.LotId);
        b.HasIndex(x => x.CreatedById);
        b.HasIndex(x => x.ApprovedById);
        b.HasIndex(x => x.ApprovalEventId);
        b.HasIndex(x => x.CreatedAt);
        b.HasOne(x => x.Product).WithMany().HasForeignKey(x => x.ProductId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Lot>().WithMany().HasForeignKey(x => x.LotId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.CreatedBy).WithMany().HasForeignKey(x => x.CreatedById).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.ApprovedBy).WithMany().HasForeignKey(x => x.ApprovedById).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<ApprovalEvent>().WithMany().HasForeignKey(x => x.ApprovalEventId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class StockCountConfiguration : IEntityTypeConfiguration<StockCount>
{
    public void Configure(EntityTypeBuilder<StockCount> b)
    {
        b.ToTable("stock_counts");
        b.Property(x => x.Name).HasMaxLength(80).IsRequired();
        b.HasIndex(x => x.Number).IsUnique();
        b.HasIndex(x => x.Status);
        b.HasIndex(x => x.CategoryId);
        b.HasIndex(x => x.StartedById);
        b.HasIndex(x => x.PostedById);
        b.HasOne<Category>().WithMany().HasForeignKey(x => x.CategoryId).OnDelete(DeleteBehavior.SetNull);
        b.HasOne(x => x.StartedBy).WithMany().HasForeignKey(x => x.StartedById).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<AppUser>().WithMany().HasForeignKey(x => x.PostedById).OnDelete(DeleteBehavior.Restrict);
        b.HasMany(x => x.Lines).WithOne().HasForeignKey(x => x.StockCountId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class StockCountLineConfiguration : IEntityTypeConfiguration<StockCountLine>
{
    public void Configure(EntityTypeBuilder<StockCountLine> b)
    {
        b.ToTable("stock_count_lines");
        b.Property(x => x.SystemQtyAtStart).Qty();
        b.Property(x => x.CountedQty).Qty();
        b.Property(x => x.ExpectedAtCount).Qty();
        b.Property(x => x.Variance).Qty();
        b.HasIndex(x => new { x.StockCountId, x.ProductId }).IsUnique();
        b.HasIndex(x => x.ProductId);
        b.HasOne(x => x.Product).WithMany().HasForeignKey(x => x.ProductId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class DocumentSequenceConfiguration : IEntityTypeConfiguration<DocumentSequence>
{
    public void Configure(EntityTypeBuilder<DocumentSequence> b)
    {
        b.ToTable("document_sequences");
        b.HasKey(x => x.Key);
        b.Property(x => x.Key).HasMaxLength(20);
    }
}
