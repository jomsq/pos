using Application.Approvals;
using Application.Common;
using Application.Inventory;
using Contracts.Common;
using Contracts.Inventory;
using Domain.Entities;
using FluentAssertions;
using NSubstitute;

namespace Application.Tests.Services;

public class InventoryRulesTests
{
    private static readonly DateOnly Today = new(2026, 10, 19);

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    [Theory]
    [InlineData(-1, ExpiryStatus.Expired)]
    [InlineData(-30, ExpiryStatus.Expired)]
    [InlineData(0, ExpiryStatus.Within7Days)]
    [InlineData(7, ExpiryStatus.Within7Days)]
    [InlineData(8, ExpiryStatus.Within30Days)]
    [InlineData(30, ExpiryStatus.Within30Days)]
    [InlineData(31, ExpiryStatus.Later)]
    public void Status_DaysToExpiry_PicksBucket(int days, ExpiryStatus expected)
    {
        ExpiryRules.Status(Today.AddDays(days), Today).Should().Be(expected);
        ExpiryRules.DaysToExpiry(Today.AddDays(days), Today).Should().Be(days);
    }

    [Fact]
    public void Status_NoExpiryDate_IsLater()
    {
        ExpiryRules.Status(null, Today).Should().Be(ExpiryStatus.Later);
        ExpiryRules.DaysToExpiry(null, Today).Should().BeNull();
    }

    [Fact]
    public void Today_LateEveningUtc_IsNextDayInManila()
    {
        var clock = new FixedClock(new DateTimeOffset(2026, 10, 19, 17, 0, 0, TimeSpan.Zero));

        StoreTime.Today(clock).Should().Be(new DateOnly(2026, 10, 20));
        StoreTime.StartOfDayUtc(new DateOnly(2026, 10, 20)).Should().Be(new DateTime(2026, 10, 19, 16, 0, 0, DateTimeKind.Utc));
    }

    [Fact]
    public void DocumentRefs_Formats_MatchTheSpec()
    {
        DocumentRefs.PurchaseOrder(233).Should().Be("PO-0233");
        DocumentRefs.StockReceipt(1).Should().Be("RCV-0001");
        DocumentRefs.Adjustment(87).Should().Be("ADJ-0087");
        DocumentRefs.Sale(418).Should().Be("SI 00000418");
        DocumentRefs.StockCount(12).Should().Be("COUNT #12");
        DocumentRefs.Opening.Should().Be("OPENING");
    }

    [Theory]
    [InlineData(AdjustmentReason.FoundCorrection, "ADJ-0087 found")]
    [InlineData(AdjustmentReason.Damaged, "ADJ-0087 damaged")]
    [InlineData(AdjustmentReason.Expired, "ADJ-0087 expired")]
    [InlineData(AdjustmentReason.LostStolen, "ADJ-0087 lost/stolen")]
    public void AdjustmentMovement_Reason_InLowerCaseWords(AdjustmentReason reason, string expected)
    {
        DocumentRefs.AdjustmentMovement("ADJ-0087", reason).Should().Be(expected);
    }

    [Fact]
    public void MovementTypes_EveryType_RoundTrips()
    {
        foreach (var type in Enum.GetValues<StockMovementType>())
        {
            MovementTypes.FromContract(MovementTypes.ToContract(type)).Should().Be(type);
            MovementTypes.ToContract(type).ToString().Should().Be(type.ToString());
        }

        Enum.GetValues<MovementType>().Should().HaveSameCount(Enum.GetValues<StockMovementType>());
        MovementTypes.ToContract(StockMovementType.Return).Should().Be(MovementType.Return);
        MovementTypes.FromContract(MovementType.Return).Should().Be(StockMovementType.Return);
    }

    [Fact]
    public void Resolve_BaseUnitOrPackIgnoringCase_ReturnsPackSize()
    {
        var product = new Product { BaseUnit = "pc", Units = [new ProductUnit { Name = "box", QtyInBase = 72 }] };

        ProductUnits.Resolve(product, "PC").Should().Be(("pc", 1m));
        ProductUnits.Resolve(product, " Box ").Should().Be(("box", 72m));
        ProductUnits.Resolve(product, "case").Should().BeNull();
    }

    [Fact]
    public void Largest_PicksBiggestPackOrBaseUnit()
    {
        var withUnits = new Product
        {
            BaseUnit = "bottle",
            Units = [new ProductUnit { Name = "pack", QtyInBase = 6 }, new ProductUnit { Name = "case", QtyInBase = 12 }],
        };

        ProductUnits.Largest(withUnits).Should().Be(("case", 12m));
        ProductUnits.Largest(new Product { BaseUnit = "kg" }).Should().Be(("kg", 1m));
    }

    private static (StockApprovals Sut, IApprovalService Approvals) Approvals(UserRole role, PermissionMode mode)
    {
        var permissions = Substitute.For<IPermissionService>();
        permissions.GetModeAsync(role, PermissionKey.ManageStock, Arg.Any<CancellationToken>()).Returns(mode);
        var approvals = Substitute.For<IApprovalService>();
        var user = Substitute.For<ICurrentUser>();
        user.Role.Returns(role);
        user.UserId.Returns(Guid.Parse("00000000-0000-0000-0000-00000000000a"));
        return (new StockApprovals(permissions, approvals, user), approvals);
    }

    [Fact]
    public async Task ApproveAsync_ManagerAllowed_ApprovesOwnWithoutToken()
    {
        var (sut, approvals) = Approvals(UserRole.Manager, PermissionMode.Allowed);

        var result = await sut.ApproveAsync(ApprovalAction.StockAdjustment, null, CancellationToken.None);

        result.ApprovedById.Should().Be(Guid.Parse("00000000-0000-0000-0000-00000000000a"));
        result.ApprovalEventId.Should().BeNull();
        await approvals.DidNotReceiveWithAnyArgs().ConsumeAsync(default, default, default);
    }

    [Theory]
    [InlineData(UserRole.Cashier, PermissionMode.Allowed)]
    [InlineData(UserRole.Cashier, PermissionMode.Pin)]
    [InlineData(UserRole.Manager, PermissionMode.Pin)]
    public async Task ApproveAsync_CashierOrPinRole_ConsumesTokenForAction(UserRole role, PermissionMode mode)
    {
        var (sut, approvals) = Approvals(role, mode);
        var managerId = Guid.NewGuid();
        var eventId = Guid.NewGuid();
        approvals.ConsumeAsync("token", ApprovalAction.LotWriteOff, Arg.Any<CancellationToken>())
            .Returns(new ApprovalEvent { Id = eventId, ApproverId = managerId });

        var result = await sut.ApproveAsync(ApprovalAction.LotWriteOff, "token", CancellationToken.None);

        result.Should().Be(new StockApproval(managerId, eventId));
    }

    [Theory]
    [InlineData(UserRole.Cashier)]
    [InlineData(UserRole.Manager)]
    public async Task ApproveAsync_Denied_Forbidden(UserRole role)
    {
        var (sut, approvals) = Approvals(role, PermissionMode.Denied);

        var act = () => sut.ApproveAsync(ApprovalAction.StockAdjustment, "token", CancellationToken.None);

        await act.Should().ThrowAsync<ForbiddenException>();
        await sut.Invoking(s => s.EnsureNotDeniedAsync(CancellationToken.None)).Should().ThrowAsync<ForbiddenException>();
        await approvals.DidNotReceiveWithAnyArgs().ConsumeAsync(default, default, default);
    }
}
