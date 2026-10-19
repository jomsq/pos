using Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Infrastructure.Persistence.Configurations;

internal sealed class RefundConfiguration : IEntityTypeConfiguration<Refund>
{
    public void Configure(EntityTypeBuilder<Refund> b)
    {
        b.ToTable("refunds");
        b.Property(x => x.Id).ValueGeneratedNever();
        b.Property(x => x.ReferenceNo).HasMaxLength(40);
        b.HasIndex(x => new { x.TerminalId, x.Number }).IsUnique();
        b.HasIndex(x => x.SaleId);
        b.HasIndex(x => x.ShiftId);
        b.HasIndex(x => x.CashierId);
        b.HasIndex(x => x.ApprovedById);
        b.HasIndex(x => x.ApprovalEventId);
        b.HasIndex(x => x.CreatedAt);
        b.HasOne(x => x.Sale).WithMany().HasForeignKey(x => x.SaleId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Shift>().WithMany().HasForeignKey(x => x.ShiftId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.Terminal).WithMany().HasForeignKey(x => x.TerminalId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.Cashier).WithMany().HasForeignKey(x => x.CashierId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.ApprovedBy).WithMany().HasForeignKey(x => x.ApprovedById).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<ApprovalEvent>().WithMany().HasForeignKey(x => x.ApprovalEventId).OnDelete(DeleteBehavior.Restrict);
        b.HasMany(x => x.Lines).WithOne().HasForeignKey(x => x.RefundId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class RefundLineConfiguration : IEntityTypeConfiguration<RefundLine>
{
    public void Configure(EntityTypeBuilder<RefundLine> b)
    {
        b.ToTable("refund_lines");
        b.Property(x => x.NameSnapshot).HasMaxLength(120).IsRequired();
        b.Property(x => x.Unit).HasMaxLength(20).IsRequired();
        b.Property(x => x.TierName).HasMaxLength(60);
        b.Property(x => x.Qty).Qty();
        b.Property(x => x.UnitCost).Cost();
        b.HasIndex(x => x.RefundId);
        b.HasIndex(x => x.SaleLineId);
        b.HasIndex(x => x.ProductId);
        b.HasOne<SaleLine>().WithMany().HasForeignKey(x => x.SaleLineId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Product>().WithMany().HasForeignKey(x => x.ProductId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class PaidOutConfiguration : IEntityTypeConfiguration<PaidOut>
{
    public void Configure(EntityTypeBuilder<PaidOut> b)
    {
        b.ToTable("paid_outs");
        b.Property(x => x.Id).ValueGeneratedNever();
        b.Property(x => x.Description).HasMaxLength(120).IsRequired();
        b.HasIndex(x => x.ShiftId);
        b.HasIndex(x => new { x.TerminalId, x.CreatedAt });
        b.HasIndex(x => x.CashierId);
        b.HasIndex(x => x.ApprovedById);
        b.HasIndex(x => x.ApprovalEventId);
        b.HasOne<Shift>().WithMany().HasForeignKey(x => x.ShiftId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.Terminal).WithMany().HasForeignKey(x => x.TerminalId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.Cashier).WithMany().HasForeignKey(x => x.CashierId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.ApprovedBy).WithMany().HasForeignKey(x => x.ApprovedById).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<ApprovalEvent>().WithMany().HasForeignKey(x => x.ApprovalEventId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class ZReadingConfiguration : IEntityTypeConfiguration<ZReading>
{
    public void Configure(EntityTypeBuilder<ZReading> b)
    {
        b.ToTable("z_readings");
        b.Property(x => x.PreviousAccumulatedSales).HasPrecision(16, 2);
        b.Property(x => x.PresentAccumulatedSales).HasPrecision(16, 2);
        b.Property(x => x.HeaderStoreName).HasMaxLength(120).IsRequired();
        b.Property(x => x.HeaderOperatorName).HasMaxLength(120);
        b.Property(x => x.HeaderAddress).HasMaxLength(250);
        b.Property(x => x.HeaderVatRegTin).HasMaxLength(30);
        b.Property(x => x.HeaderMachineId).HasMaxLength(40);
        b.Property(x => x.HeaderSerialNo).HasMaxLength(40);
        b.Property(x => x.HeaderPtuNo).HasMaxLength(40);
        b.Property(x => x.HeaderPosProviderName).HasMaxLength(120);
        b.Property(x => x.HeaderAccreditationNo).HasMaxLength(60);
        b.Property(x => x.HeaderReceiptFooter).HasMaxLength(200);
        b.HasIndex(x => new { x.TerminalId, x.ZCounter }).IsUnique();
        b.HasIndex(x => x.ReportAt);
        b.HasIndex(x => x.CreatedById);
        b.HasIndex(x => x.ApprovedById);
        b.HasIndex(x => x.ApprovalEventId);
        b.HasOne(x => x.Terminal).WithMany().HasForeignKey(x => x.TerminalId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.CreatedBy).WithMany().HasForeignKey(x => x.CreatedById).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.ApprovedBy).WithMany().HasForeignKey(x => x.ApprovedById).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<ApprovalEvent>().WithMany().HasForeignKey(x => x.ApprovalEventId).OnDelete(DeleteBehavior.Restrict);
        b.HasMany(x => x.Methods).WithOne().HasForeignKey(x => x.ZReadingId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class ZReadingMethodConfiguration : IEntityTypeConfiguration<ZReadingMethod>
{
    public void Configure(EntityTypeBuilder<ZReadingMethod> b)
    {
        b.ToTable("z_reading_methods");
        b.HasIndex(x => new { x.ZReadingId, x.Kind, x.Method }).IsUnique();
    }
}
