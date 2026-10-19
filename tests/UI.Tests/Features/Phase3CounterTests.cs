using Bunit;
using Contracts.Catalog;
using Contracts.Common;
using Contracts.Sales;
using FluentAssertions;
using Microsoft.AspNetCore.Components.Forms;
using NSubstitute;
using UI.Features.Checkout;
using UI.Features.Products;
using UI.Features.Sales;
using UI.Services.Api;
using UI.Services.Counter;
using UI.Tests.Support;

namespace UI.Tests.Features;

public sealed class Phase3CounterTests : PosTestContext
{
    [Fact]
    public void FindItemDialog_NoResults_DidYouMeanPicksSuggestion()
    {
        SignInAtCounter();
        var chilimansi = TestData.Pancit with { Id = Guid.NewGuid(), Name = "Pancit Canton Chilimansi 60g" };
        Catalog.LookupAsync(default!, default).ReturnsForAnyArgs(ApiResult<IReadOnlyList<CounterProductDto>>.Success([]));
        Catalog.SuggestAsync("chilimansi 80g", Arg.Any<CancellationToken>()).Returns(ApiResult<IReadOnlyList<CounterProductDto>>.Success([chilimansi]));
        CounterProductDto? picked = null;
        string? addedNew = null;

        var cut = Render<FindItemDialog>(p => p
            .Add(x => x.InitialQuery, "chilimansi 80g")
            .Add(x => x.CanAddProduct, true)
            .Add(x => x.OnPick, product => picked = product)
            .Add(x => x.OnAddNew, name => addedNew = name));

        cut.WaitForAssertion(() => cut.Find("[data-testid=suggestion]").TextContent.Should().Be("Did you mean Pancit Canton Chilimansi 60g?"));
        cut.Find("[data-testid=suggestion] b").TextContent.Should().Be("Pancit Canton Chilimansi 60g");
        cut.Markup.Should().Contain("No product named \"chilimansi 80g\"");
        cut.FindAll("button").Single(b => b.TextContent == "Add as new · F10").Should().NotBeNull();

        cut.Find("button.use-suggestion").TextContent.Should().Be("Use suggestion · Enter");
        cut.Find("input").KeyDown("Enter");

        picked.Should().Be(chilimansi);
        addedNew.Should().BeNull();
    }

    [Fact]
    public void FindItemDialog_TwoLetters_DoesNotAskForSuggestions()
    {
        SignInAtCounter();
        Catalog.LookupAsync(default!, default).ReturnsForAnyArgs(ApiResult<IReadOnlyList<CounterProductDto>>.Success([]));

        var cut = Render<FindItemDialog>(p => p.Add(x => x.InitialQuery, "zz"));

        cut.WaitForAssertion(() => cut.Markup.Should().Contain("Check the spelling"));
        Catalog.DidNotReceiveWithAnyArgs().SuggestAsync(default!, default);
    }

    [Fact]
    public void DiscountDialog_ScPwd_RequiresAndSendsIdType()
    {
        SignInAtCounter();
        CartDiscount? applied = null;
        var cut = Render<DiscountDialog>(p => p.Add(x => x.Current, CartDiscount.None).Add(x => x.OnApply, d => applied = d));

        cut.Find("input[maxlength='40']").Input("SC-0001234");
        cut.Find("input[maxlength='120']").Input("Lola Remedios");
        cut.Find("button[type=submit]").Click();
        applied.Should().BeNull();
        cut.Markup.Should().Contain("Pick Senior citizen or PWD.");

        cut.FindAll(".id-type button").Single(b => b.TextContent == "PWD").Click();
        cut.Find("button[type=submit]").Click();

        applied.Should().NotBeNull();
        applied!.Kind.Should().Be(DiscountKind.ScPwd);
        applied.IdType.Should().Be(ScPwdType.Pwd);

        Cart.Add(TestData.Pancit, 1);
        Cart.SetDiscount(applied);
        var request = Cart.BuildSale([new PaymentRequest(PaymentMethod.Cash, 1, 1, null, null, null)]);
        request.Discount!.IdType.Should().Be(ScPwdType.Pwd);
        request.Discount.IdNumber.Should().Be("SC-0001234");
    }

    [Fact]
    public void CounterSales_ScannedReceiptBarcode_SearchesBySiAndOpensTheSale()
    {
        SignInAtCounter();
        var detail = Phase3Data.DesignSale();
        var item = new SaleListItemDto(detail.Receipt.Id, "00000402", detail.Receipt.CreatedAt, TestData.TerminalId, "T-01", "Ana R.",
            CustomerType.Retail, null, DiscountKind.None, 3, 1312m, 0m, [PaymentMethod.Cash]);
        Sales.GetSalesAsync(Arg.Is<SaleQuery>(q => q.SiNo == "SI-00000402"), Arg.Any<CancellationToken>())
            .Returns(ApiResult<PagedResult<SaleListItemDto>>.Success(new([item], 1, 1, 20)));
        Sales.GetSaleAsync(detail.Receipt.Id, Arg.Any<CancellationToken>()).Returns(ApiResult<SaleDetailDto>.Success(detail));

        var cut = Render<CounterSales>();
        cut.WaitForAssertion(() => cut.Markup.Should().Contain("No sales yet today"));
        Sales.Received().GetSalesAsync(Arg.Is<SaleQuery>(q => q.From == DateOnly.FromDateTime(DateTime.Now) && q.SiNo == null), Arg.Any<CancellationToken>());

        var search = cut.Find("#si-search");
        search.Input("SI-00000402");
        search.KeyDown("Enter");

        cut.WaitForAssertion(() => cut.Find(".si").TextContent.Should().Be("SI 00000402"));
        cut.Find("[role=document]").TextContent.Should().Contain("Sardines in Tomato Sauce 155g");
        cut.Find("button.refund").HasAttribute("disabled").Should().BeFalse();
    }

    [Fact]
    public void ImportDialog_PreviewWithErrors_ListsErrorsFirstAndBlocksConfirm()
    {
        SignInBackOffice();
        var preview = new ImportPreviewDto(3, 1, 1, 0, 1, [], ["Snacks"],
        [
            new ImportRowResultDto(2, "NDL-0060", "Pancit Canton Original 60g", ImportAction.Update, [], ["retail_price 16.00 → 17.00"]),
            new ImportRowResultDto(3, "SNK-0001", "Chips 60g", ImportAction.Create, [], []),
            new ImportRowResultDto(4, "BEV-1500", "Softdrink 1.5L", ImportAction.Error, ["retail_price must be more than 0"], []),
        ]);
        Catalog.PreviewImportAsync(default!, default).ReturnsForAnyArgs(ApiResult<ImportPreviewDto>.Success(preview));

        var cut = Render<ImportDialog>();
        cut.FindComponent<InputFile>().UploadFiles(InputFileContent.CreateFromText("sku,name,retail_price\n", "products.csv", contentType: "text/csv"));

        cut.WaitForAssertion(() => cut.Find("[data-testid=import-counts]").TextContent.Should().Contain("3 rows").And.Contain("1 new").And.Contain("1 updates").And.Contain("1 errors"));
        var rows = cut.FindAll("[role=row][data-action]");
        rows[0].GetAttribute("data-action").Should().Be("Error");
        rows[0].TextContent.Should().Contain("retail_price must be more than 0");
        rows[2].TextContent.Should().Contain("retail_price 16.00 → 17.00");
        cut.Markup.Should().Contain("New categories to create: Snacks");
        cut.Find("button.confirm").HasAttribute("disabled").Should().BeTrue();
        cut.Markup.Should().Contain("Nothing is imported while any row has an error.");
        Catalog.Received(1).PreviewImportAsync(Arg.Is<FileUpload>(f => f.FileName == "products.csv" && f.Bytes.Length > 0), Arg.Any<CancellationToken>());
    }

    [Fact]
    public void ImportDialog_CleanPreview_ConfirmImportsSameFile()
    {
        SignInBackOffice();
        Catalog.PreviewImportAsync(default!, default).ReturnsForAnyArgs(ApiResult<ImportPreviewDto>.Success(
            new ImportPreviewDto(1, 1, 0, 0, 0, [], [], [new ImportRowResultDto(2, "SNK-0001", "Chips 60g", ImportAction.Create, [], [])])));
        Catalog.ImportAsync(default!, default).ReturnsForAnyArgs(ApiResult<ImportResultDto>.Success(new ImportResultDto(1, 0, 0, [])));
        ImportResultDto? done = null;

        var cut = Render<ImportDialog>(p => p.Add(x => x.OnImported, r => done = r));
        cut.FindComponent<InputFile>().UploadFiles(InputFileContent.CreateFromText("sku,name,retail_price\nSNK-0001,Chips 60g,25\n", "chips.csv"));
        cut.WaitForAssertion(() => cut.Find("button.confirm").HasAttribute("disabled").Should().BeFalse());

        cut.Find("button.confirm").Click();

        cut.WaitForAssertion(() => done.Should().NotBeNull());
        Catalog.Received(1).ImportAsync(Arg.Is<FileUpload>(f => f.FileName == "chips.csv"), Arg.Any<CancellationToken>());
    }

    [Fact]
    public void ProductList_FirstRun_OffersImportAndTemplate()
    {
        SignInBackOffice();
        Catalog.GetProductsAsync(default!, default).ReturnsForAnyArgs(ApiResult<PagedResult<ProductListItemDto>>.Success(new([], 0, 1, 25)));
        Catalog.GetCategoriesAsync(default).ReturnsForAnyArgs(ApiResult<IReadOnlyList<CategoryDto>>.Success([]));
        var template = "sku,name\n"u8.ToArray();
        Catalog.DownloadImportTemplateAsync(default).ReturnsForAnyArgs(ApiResult<FileDownload>.Success(new FileDownload("products-template.csv", "text/csv", template)));

        var cut = Render<ProductList>();

        cut.WaitForAssertion(() => cut.Markup.Should().Contain("Add your first products"));
        cut.Markup.Should().Contain("Import a spreadsheet, or scan items one by one.");
        cut.FindAll(".state a, .state button").Select(b => b.TextContent).Should().Contain(["Scan to add", "Import CSV", "Download CSV template"]);

        cut.Find("button.template-link").Click();
        cut.WaitForAssertion(() => Files.Received(1).SaveAsync("products-template.csv", "text/csv", template, Arg.Any<CancellationToken>()));
    }
}
