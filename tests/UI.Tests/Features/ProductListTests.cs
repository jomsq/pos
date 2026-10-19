using Bunit;
using Contracts.Catalog;
using Contracts.Common;
using FluentAssertions;
using NSubstitute;
using UI.Features.Products;
using UI.Services.Api;
using UI.Tests.Support;

namespace UI.Tests.Features;

public sealed class ProductListTests : PosTestContext
{
    public ProductListTests()
    {
        SignInBackOffice();
        Catalog.GetCategoriesAsync(default).ReturnsForAnyArgs(ApiResult<IReadOnlyList<CategoryDto>>.Success([]));
    }

    [Fact]
    public void ProductList_WhileLoading_ShowsLoadingState()
    {
        var pending = new TaskCompletionSource<ApiResult<PagedResult<ProductListItemDto>>>();
        Catalog.GetProductsAsync(default!, default).ReturnsForAnyArgs(pending.Task);

        var cut = Render<ProductList>();

        cut.Find("[role=status]").TextContent.Should().Contain("Loading");
    }

    [Fact]
    public void ProductList_ServerError_ShowsErrorWithRetry()
    {
        Catalog.GetProductsAsync(default!, default).ReturnsForAnyArgs(ApiResult<PagedResult<ProductListItemDto>>.Fail(ApiStatus.Error));

        var cut = Render<ProductList>();

        cut.WaitForAssertion(() => cut.Find("[role=alert]").TextContent.Should().Contain("Something went wrong").And.Contain("Try again"));
    }

    [Fact]
    public void ProductList_Offline_ShowsOfflineState()
    {
        Catalog.GetProductsAsync(default!, default).ReturnsForAnyArgs(ApiResult<PagedResult<ProductListItemDto>>.Fail(ApiStatus.Offline));

        var cut = Render<ProductList>();

        cut.WaitForAssertion(() => cut.Find("[role=alert]").TextContent.Should().Contain("Can't reach the server"));
    }

    [Fact]
    public void ProductList_NoProducts_ShowsFirstRunState()
    {
        Catalog.GetProductsAsync(default!, default).ReturnsForAnyArgs(ApiResult<PagedResult<ProductListItemDto>>.Success(new([], 0, 1, 25)));

        var cut = Render<ProductList>();

        cut.WaitForAssertion(() => cut.Markup.Should().Contain("Add your first products"));
        cut.Markup.Should().Contain("Scan to add");
    }

    [Fact]
    public void ProductList_WithProducts_ShowsBadgesMarginAndTiers()
    {
        var items = new List<ProductListItemDto>
        {
            new(Guid.NewGuid(), "Corned Beef 150g", "CAN-0150", "4800047010125", null, "Canned", "can", 0, 24, 56, 47.5m, 1, 53, true),
            new(Guid.NewGuid(), "Pancit Canton Chilimansi 60g", "NDL-0061", null, null, "Noodles", "pc", 48, 72, 16, 13.2m, 3, 14, true),
        };
        Catalog.GetProductsAsync(default!, default).ReturnsForAnyArgs(ApiResult<PagedResult<ProductListItemDto>>.Success(new(items, 2, 1, 25)));

        var cut = Render<ProductList>();

        cut.WaitForAssertion(() => cut.FindAll("[role=row]").Should().HaveCount(3));
        cut.Find(".badge-out").TextContent.Should().Be("Out");
        cut.Find(".badge-low").TextContent.Should().Be("Low");
        cut.Markup.Should().Contain("3 tiers · from ₱14.00").And.Contain("1 tier · ₱53.00").And.Contain("18%");
        cut.Markup.Should().Contain("Showing 1–2 of 2 · sorted by name");
    }

    [Fact]
    public void ProductList_FilteredToNothing_ShowsNoMatchState()
    {
        Catalog.GetProductsAsync(default!, default).ReturnsForAnyArgs(ApiResult<PagedResult<ProductListItemDto>>.Success(new([], 0, 1, 25)));
        var cut = Render<ProductList>();

        cut.Find("button.low").Click();

        cut.WaitForAssertion(() => cut.Markup.Should().Contain("No products match these filters"));
    }
}
