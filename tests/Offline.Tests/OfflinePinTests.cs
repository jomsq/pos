using FluentAssertions;
using Offline.Tests.Support;

namespace Offline.Tests;

public class OfflinePinTests
{
    [Fact]
    public async Task Verify_CorrectPin_ReturnsApprover()
    {
        await using var store = new SqliteLocalStore($"file:pin-{Guid.NewGuid():N}?mode=memory&cache=shared");
        await store.SaveCatalogAsync(TestCatalog.Snapshot());
        var pin = new OfflinePin(store);

        var approver = await pin.VerifyAsync(TestCatalog.ApproverId, TestCatalog.ApproverPin);

        approver.Should().NotBeNull();
        approver!.UserId.Should().Be(TestCatalog.ApproverId);
    }

    [Fact]
    public async Task Verify_WrongPin_ReturnsNull()
    {
        await using var store = new SqliteLocalStore($"file:pin-{Guid.NewGuid():N}?mode=memory&cache=shared");
        await store.SaveCatalogAsync(TestCatalog.Snapshot());
        var pin = new OfflinePin(store);

        (await pin.VerifyAsync(TestCatalog.ApproverId, "9999")).Should().BeNull();
    }

    [Fact]
    public async Task Verify_UnknownApprover_ReturnsNull()
    {
        await using var store = new SqliteLocalStore($"file:pin-{Guid.NewGuid():N}?mode=memory&cache=shared");
        await store.SaveCatalogAsync(TestCatalog.Snapshot());
        var pin = new OfflinePin(store);

        (await pin.VerifyAsync(Guid.NewGuid(), TestCatalog.ApproverPin)).Should().BeNull();
    }
}
