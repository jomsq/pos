using Application.Catalog;
using Application.Inventory;
using Application.Purchasing;
using Application.Suppliers;
using Contracts.Catalog;
using Contracts.Inventory;
using FluentAssertions;

namespace Application.Tests.Services;

public class InventoryValidatorTests
{
    private static readonly Guid ProductId = Guid.NewGuid();

    [Theory]
    [InlineData(AdjustmentReason.Damaged, -2, true)]
    [InlineData(AdjustmentReason.Expired, -1, true)]
    [InlineData(AdjustmentReason.LostStolen, -3, true)]
    [InlineData(AdjustmentReason.FoundCorrection, 3, true)]
    [InlineData(AdjustmentReason.FoundCorrection, -3, true)]
    [InlineData(AdjustmentReason.Damaged, 2, false)]
    [InlineData(AdjustmentReason.Expired, 1, false)]
    [InlineData(AdjustmentReason.LostStolen, 1, false)]
    [InlineData(AdjustmentReason.FoundCorrection, 0, false)]
    [InlineData(AdjustmentReason.Damaged, 0, false)]
    public void CreateAdjustment_QtySign_DependsOnReason(AdjustmentReason reason, int qty, bool valid)
    {
        var result = new CreateAdjustmentRequestValidator().Validate(new CreateAdjustmentRequest { ProductId = ProductId, Reason = reason, Qty = qty });

        result.IsValid.Should().Be(valid);
        if (!valid)
        {
            result.Errors.Should().OnlyContain(e => e.PropertyName == "Qty");
        }
    }

    [Fact]
    public void CreateAdjustment_PositiveQtyWithLot_Fails()
    {
        var result = new CreateAdjustmentRequestValidator().Validate(new CreateAdjustmentRequest
        {
            ProductId = ProductId,
            Reason = AdjustmentReason.FoundCorrection,
            Qty = 2,
            LotId = Guid.NewGuid(),
        });

        result.Errors.Should().ContainSingle(e => e.PropertyName == "LotId");
    }

    private static SaveStockReceiptLineRequest ReceiptLine(decimal received) => new(ProductId, null, "pc", 0, received, 10m, null);

    [Fact]
    public void SaveReceipt_NoLines_Fails()
    {
        var result = new SaveStockReceiptRequestValidator().Validate(new SaveStockReceiptRequest { SupplierId = Guid.NewGuid() });

        result.Errors.Should().Contain(e => e.PropertyName == "Lines");
    }

    [Fact]
    public void SaveReceipt_PostWithNothingReceived_FailsButDraftPasses()
    {
        var draft = new SaveStockReceiptRequest { SupplierId = Guid.NewGuid(), Lines = [ReceiptLine(0)] };
        var validator = new SaveStockReceiptRequestValidator();

        validator.Validate(draft).IsValid.Should().BeTrue();
        validator.Validate(draft with { Post = true }).Errors.Should().Contain(e => e.ErrorMessage.Contains("at least one item"));
        validator.Validate(draft with { Post = true, Lines = [ReceiptLine(0), ReceiptLine(3)] }).IsValid.Should().BeTrue();
    }

    [Fact]
    public void SaveReceipt_NegativeReceived_Fails()
    {
        var result = new SaveStockReceiptRequestValidator().Validate(new SaveStockReceiptRequest { SupplierId = Guid.NewGuid(), Lines = [ReceiptLine(-1)] });

        result.IsValid.Should().BeFalse();
    }

    [Theory]
    [InlineData(0, 10, false)]
    [InlineData(-1, 10, false)]
    [InlineData(4, -1, false)]
    [InlineData(4, 0, true)]
    [InlineData(0.5, 950.40, true)]
    public void SavePurchaseOrder_LineQtyAndCost(double ordered, double cost, bool valid)
    {
        var request = new SavePurchaseOrderRequest
        {
            SupplierId = Guid.NewGuid(),
            Lines = [new SavePurchaseOrderLineRequest(ProductId, "box", (decimal)ordered, (decimal)cost, null)],
        };

        new SavePurchaseOrderRequestValidator().Validate(request).IsValid.Should().Be(valid);
    }

    [Fact]
    public void SavePurchaseOrder_DraftWithoutLines_Passes()
    {
        new SavePurchaseOrderRequestValidator().Validate(new SavePurchaseOrderRequest { SupplierId = Guid.NewGuid() })
            .IsValid.Should().BeTrue();
    }

    [Theory]
    [InlineData("orders@luzongrocery.local", true)]
    [InlineData(null, true)]
    [InlineData("not-an-email", false)]
    public void SaveSupplier_Email(string? email, bool valid)
    {
        new SaveSupplierRequestValidator().Validate(new SaveSupplierRequest { Name = "Luzon Grocery Distributors", Email = email })
            .IsValid.Should().Be(valid);
    }

    [Fact]
    public void SaveSupplier_NoName_Fails()
    {
        new SaveSupplierRequestValidator().Validate(new SaveSupplierRequest { Name = " " }).IsValid.Should().BeFalse();
    }

    [Fact]
    public void StartCount_NameRequiredAndNoEmptyIds()
    {
        var validator = new StartStockCountRequestValidator();

        validator.Validate(new StartStockCountRequest("Canned goods aisle", null, null)).IsValid.Should().BeTrue();
        validator.Validate(new StartStockCountRequest("", null, null)).IsValid.Should().BeFalse();
        validator.Validate(new StartStockCountRequest("Aisle", null, [Guid.Empty])).IsValid.Should().BeFalse();
    }

    [Fact]
    public void RecordCount_Negative_Fails()
    {
        new RecordCountRequestValidator().Validate(new RecordCountRequest(-1)).IsValid.Should().BeFalse();
        new RecordCountRequestValidator().Validate(new RecordCountRequest(0)).IsValid.Should().BeTrue();
    }

    [Fact]
    public void BulkCategory_NeedsProducts()
    {
        var validator = new BulkCategoryRequestValidator();

        validator.Validate(new BulkCategoryRequest([], null)).IsValid.Should().BeFalse();
        validator.Validate(new BulkCategoryRequest([Guid.NewGuid()], null)).IsValid.Should().BeTrue();
        validator.Validate(new BulkCategoryRequest(Enumerable.Range(0, 1001).Select(_ => Guid.NewGuid()).ToList(), null))
            .IsValid.Should().BeFalse();
    }
}
