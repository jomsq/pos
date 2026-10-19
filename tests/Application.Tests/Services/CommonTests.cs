using Application.Common;
using Contracts.Common;
using Domain.Entities;
using FluentAssertions;
using Microsoft.AspNetCore.Identity;

namespace Application.Tests.Services;

public class CommonTests
{
    private sealed class ManualClock(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = now;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    [Theory]
    [InlineData("Liza M.", "LM")]
    [InlineData("Ana R.", "AR")]
    [InlineData("Owner", "OW")]
    [InlineData("  ben  tan  ", "BT")]
    [InlineData("", "?")]
    public void Initials_DisplayName_ReturnsTwoLetters(string name, string expected)
    {
        Names.Initials(name).Should().Be(expected);
    }

    [Fact]
    public void Hash_SameInput_IsStableHex()
    {
        SecureTokens.Hash("abc").Should().Be(SecureTokens.Hash("abc")).And.HaveLength(64);
    }

    [Fact]
    public void Create_TwoTokens_AreDifferentAndUrlSafe()
    {
        var a = SecureTokens.Create();

        a.Should().NotBe(SecureTokens.Create());
        a.Should().MatchRegex("^[A-Za-z0-9_-]{43}$");
    }

    [Fact]
    public void Check_FiveWrongPins_LocksForFiveMinutes()
    {
        var clock = new ManualClock(DateTimeOffset.UtcNow);
        var checker = new PinChecker(new PasswordHasher<AppUser>(), clock);
        var user = new AppUser { Id = Guid.NewGuid() };
        user.PinHash = checker.Hash(user, "1234");

        var results = Enumerable.Range(0, 5).Select(_ => checker.Check(user, "0000")).ToList();

        results.Take(4).Should().AllBeEquivalentTo(PinCheckResult.Invalid);
        results[4].Should().Be(PinCheckResult.Locked);
        checker.Check(user, "1234").Should().Be(PinCheckResult.Locked);

        clock.Now += TimeSpan.FromMinutes(5).Add(TimeSpan.FromSeconds(1));
        checker.Check(user, "1234").Should().Be(PinCheckResult.Ok);
        user.PinFailedCount.Should().Be(0);
    }

    [Fact]
    public void Check_CorrectPin_ResetsFailures()
    {
        var checker = new PinChecker(new PasswordHasher<AppUser>(), TimeProvider.System);
        var user = new AppUser { Id = Guid.NewGuid() };
        user.PinHash = checker.Hash(user, "1234");
        checker.Check(user, "0000");

        checker.Check(user, "1234").Should().Be(PinCheckResult.Ok);

        user.PinFailedCount.Should().Be(0);
    }

    [Fact]
    public void Check_NoPinSet_Invalid()
    {
        var checker = new PinChecker(new PasswordHasher<AppUser>(), TimeProvider.System);

        checker.Check(new AppUser(), "1234").Should().Be(PinCheckResult.Invalid);
    }

    [Theory]
    [InlineData(UserRole.Cashier, PermissionKey.Sell, PermissionMode.Allowed)]
    [InlineData(UserRole.Cashier, PermissionKey.ManualDiscount, PermissionMode.Pin)]
    [InlineData(UserRole.Cashier, PermissionKey.VoidLine, PermissionMode.Pin)]
    [InlineData(UserRole.Cashier, PermissionKey.EditProducts, PermissionMode.Denied)]
    [InlineData(UserRole.Cashier, PermissionKey.PaidOut, PermissionMode.Pin)]
    [InlineData(UserRole.Cashier, PermissionKey.EndOfDay, PermissionMode.Pin)]
    [InlineData(UserRole.Manager, PermissionKey.PaidOut, PermissionMode.Allowed)]
    [InlineData(UserRole.Manager, PermissionKey.EndOfDay, PermissionMode.Allowed)]
    [InlineData(UserRole.Manager, PermissionKey.EditProducts, PermissionMode.Allowed)]
    [InlineData(UserRole.Manager, PermissionKey.ManageSettings, PermissionMode.Denied)]
    [InlineData(UserRole.Owner, PermissionKey.ManageSettings, PermissionMode.Allowed)]
    public void PermissionDefaults_Matrix_MatchesPolicy(UserRole role, PermissionKey key, PermissionMode expected)
    {
        PermissionDefaults.All().Single(p => p.Role == role && p.Key == key).Mode.Should().Be(expected);
    }

    [Fact]
    public void PermissionDefaults_All_CoversEveryRoleAndKey()
    {
        PermissionDefaults.All().Should().HaveCount(Enum.GetValues<UserRole>().Length * Enum.GetValues<PermissionKey>().Length);
    }

    [Theory]
    [InlineData(PermissionKey.ManualDiscount, ApprovalAction.ManualDiscount)]
    [InlineData(PermissionKey.VoidLine, ApprovalAction.VoidLine)]
    [InlineData(PermissionKey.PaidOut, ApprovalAction.PaidOut)]
    [InlineData(PermissionKey.EndOfDay, ApprovalAction.EndOfDay)]
    [InlineData(PermissionKey.Refund, ApprovalAction.Refund)]
    [InlineData(PermissionKey.EditProducts, null)]
    public void ApprovalFor_Key_MapsToAction(PermissionKey key, ApprovalAction? expected)
    {
        PermissionService.ApprovalFor(key).Should().Be(expected);
    }
}
