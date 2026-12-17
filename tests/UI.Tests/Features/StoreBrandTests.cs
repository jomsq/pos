using Bunit;
using Contracts.Common;
using Contracts.Settings;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using UI.Features.Checkout;
using UI.Layout;
using UI.Platform;
using UI.Services;
using UI.Services.Api;
using UI.Tests.Support;

namespace UI.Tests.Features;

/// <summary>The store name from Settings › Store info replaces "Mini Grocery" in the sidebar, sign-in screens and checkout.</summary>
public sealed class StoreBrandTests : PosTestContext
{
    [Fact]
    public void BackOfficeLayout_ShowsStoreNameAndInitialsFromSettings()
    {
        SignInBackOffice();
        Branding("Aling Nena Store");

        var cut = RenderLayout();

        cut.WaitForAssertion(() => cut.Find(".bo-brand-name").TextContent.Trim().Should().Be("Aling Nena Store"));
        cut.Find(".bo-brand .brand-mark").TextContent.Trim().Should().Be("AN");
        _ = Services.GetRequiredService<IPreferences>().Received().SetAsync(StoreBrand.PreferenceKey, "Aling Nena Store");
    }

    [Fact]
    public async Task BackOfficeLayout_StoreNameSavedInSettings_UpdatesSidebarRightAway()
    {
        SignInBackOffice();
        Branding("Aling Nena Store");
        var cut = RenderLayout();
        cut.WaitForAssertion(() => cut.Find(".bo-brand-name").TextContent.Trim().Should().Be("Aling Nena Store"));

        await cut.InvokeAsync(() => Services.GetRequiredService<StoreBrand>().SetAsync("Tindahan ni Rosa"));

        cut.WaitForAssertion(() => cut.Find(".bo-brand-name").TextContent.Trim().Should().Be("Tindahan ni Rosa"));
        cut.Find(".bo-brand .brand-mark").TextContent.Trim().Should().Be("TN");
    }

    [Fact]
    public void BackOfficeLayout_OfflineWithNothingCached_FallsBackToMiniGrocery()
    {
        SignInBackOffice();
        Settings.GetBrandingAsync(default).ReturnsForAnyArgs(ApiResult<StoreBrandingDto>.Fail(ApiStatus.Offline));

        var cut = RenderLayout();

        cut.WaitForAssertion(() => cut.Find(".bo-brand-name").TextContent.Trim().Should().Be("Mini Grocery"));
        cut.Find(".bo-brand .brand-mark").TextContent.Trim().Should().Be("MG");
    }

    [Fact]
    public void BackOfficeLayout_OfflineWithCachedName_ShowsCachedName()
    {
        SignInBackOffice();
        Settings.GetBrandingAsync(default).ReturnsForAnyArgs(ApiResult<StoreBrandingDto>.Fail(ApiStatus.Offline));
        Services.GetRequiredService<IPreferences>().GetAsync(StoreBrand.PreferenceKey).Returns(new ValueTask<string?>("Aling Nena Store"));

        var cut = RenderLayout();

        cut.WaitForAssertion(() => cut.Find(".bo-brand-name").TextContent.Trim().Should().Be("Aling Nena Store"));
    }

    [Fact]
    public void Checkout_HeaderShowsStoreNameFromCounterSettings()
    {
        SignInAtCounter();
        Settings.GetStoreAsync(default).ReturnsForAnyArgs(ApiResult<StoreSettingsDto>.Success(TestData.Store with { StoreName = "Aling Nena Store" }));

        var cut = Render<Checkout>();

        cut.WaitForAssertion(() => cut.Find(".counter-header .brand-name").TextContent.Should().StartWith("Aling Nena Store · "));
        cut.Find(".counter-header .brand-mark").TextContent.Trim().Should().Be("AN");
    }

    private void Branding(string name) =>
        Settings.GetBrandingAsync(default).ReturnsForAnyArgs(ApiResult<StoreBrandingDto>.Success(new StoreBrandingDto(name)));

    private IRenderedComponent<BackOfficeLayout> RenderLayout() =>
        Render<BackOfficeLayout>(p => p.Add(x => x.Body, (RenderFragment)(b => b.AddContent(0, "page"))));
}
