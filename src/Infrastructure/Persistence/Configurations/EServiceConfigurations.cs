using Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Infrastructure.Persistence.Configurations;

internal sealed class EServiceSettingsConfiguration : IEntityTypeConfiguration<EServiceSettings>
{
    public void Configure(EntityTypeBuilder<EServiceSettings> b)
    {
        b.ToTable("eservice_settings");
        b.Property(x => x.LoadMargin).Rate();
        b.Property(x => x.StoreGCashNumber).HasMaxLength(40);
    }
}

internal sealed class WalletConfiguration : IEntityTypeConfiguration<Wallet>
{
    public void Configure(EntityTypeBuilder<Wallet> b)
    {
        b.ToTable("wallets");
        b.Property(x => x.Name).HasMaxLength(60).IsRequired();
        b.Property(x => x.Balance).HasPrecision(14, 2);
        b.HasIndex(x => x.Kind).IsUnique();
    }
}

internal sealed class WalletMovementConfiguration : IEntityTypeConfiguration<WalletMovement>
{
    public void Configure(EntityTypeBuilder<WalletMovement> b)
    {
        b.ToTable("wallet_movements");
        b.Property(x => x.Delta).HasPrecision(14, 2);
        b.Property(x => x.BalanceAfter).HasPrecision(14, 2);
        b.Property(x => x.Note).HasMaxLength(200);
        b.Property(x => x.RefNo).HasMaxLength(40);
        b.HasIndex(x => new { x.WalletId, x.CreatedAt });
        b.HasIndex(x => x.EServiceTransactionId);
        b.HasIndex(x => x.ById);
        b.HasIndex(x => x.ApprovedById);
        b.HasIndex(x => x.ApprovalEventId);
        b.HasOne<Wallet>().WithMany().HasForeignKey(x => x.WalletId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<EServiceTransaction>().WithMany().HasForeignKey(x => x.EServiceTransactionId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.By).WithMany().HasForeignKey(x => x.ById).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<AppUser>().WithMany().HasForeignKey(x => x.ApprovedById).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<ApprovalEvent>().WithMany().HasForeignKey(x => x.ApprovalEventId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class EServiceTransactionConfiguration : IEntityTypeConfiguration<EServiceTransaction>
{
    public void Configure(EntityTypeBuilder<EServiceTransaction> b)
    {
        b.ToTable("eservice_transactions");
        b.Property(x => x.Id).ValueGeneratedNever();
        b.Property(x => x.WalletBalanceAfter).HasPrecision(14, 2);
        b.Property(x => x.CustomerNumber).HasMaxLength(20);
        b.Property(x => x.CustomerName).HasMaxLength(120);
        b.Property(x => x.ProductLabel).HasMaxLength(80);
        b.Property(x => x.BillerName).HasMaxLength(80);
        b.Property(x => x.AccountNo).HasMaxLength(40);
        b.Property(x => x.AccountName).HasMaxLength(120);
        b.Property(x => x.ReferenceNo).HasMaxLength(40);
        b.HasIndex(x => new { x.Type, x.ReferenceNo }).IsUnique().HasFilter("reference_no IS NOT NULL");
        b.HasIndex(x => x.ShiftId);
        b.HasIndex(x => new { x.TerminalId, x.CreatedAt });
        b.HasIndex(x => x.CreatedAt);
        b.HasIndex(x => x.CashierId);
        b.HasIndex(x => x.BillerId);
        b.HasIndex(x => x.LoadPromoId);
        b.HasOne<Shift>().WithMany().HasForeignKey(x => x.ShiftId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.Terminal).WithMany().HasForeignKey(x => x.TerminalId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.Cashier).WithMany().HasForeignKey(x => x.CashierId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Biller>().WithMany().HasForeignKey(x => x.BillerId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<LoadPromo>().WithMany().HasForeignKey(x => x.LoadPromoId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class BillerConfiguration : IEntityTypeConfiguration<Biller>
{
    public void Configure(EntityTypeBuilder<Biller> b)
    {
        b.ToTable("billers");
        b.Property(x => x.Name).HasMaxLength(80).IsRequired();
        b.Property(x => x.Category).HasMaxLength(40).IsRequired();
        b.Property(x => x.AccountLabel).HasMaxLength(40).IsRequired();
        b.HasIndex(x => x.Name).IsUnique();
    }
}

internal sealed class LoadPromoConfiguration : IEntityTypeConfiguration<LoadPromo>
{
    public void Configure(EntityTypeBuilder<LoadPromo> b)
    {
        b.ToTable("load_promos");
        b.Property(x => x.Label).HasMaxLength(60).IsRequired();
        b.Property(x => x.Validity).HasMaxLength(40).IsRequired();
        b.HasIndex(x => x.Label);
    }
}
