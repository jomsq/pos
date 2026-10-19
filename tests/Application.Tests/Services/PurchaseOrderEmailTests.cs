using Application.Purchasing;
using Contracts.Inventory;
using FluentAssertions;

namespace Application.Tests.Services;

public class PurchaseOrderEmailTests
{
    private static PurchaseOrderDto Po(string productName = "Pancit Canton Chilimansi 60g", string? terms = "30-day terms", string? note = null) => new(
        Guid.NewGuid(),
        "PO-0233",
        Guid.NewGuid(),
        "Luzon Grocery Distributors",
        "orders@luzongrocery.local",
        terms,
        PoStatus.Sent,
        new DateOnly(2026, 10, 20),
        note,
        14_976m,
        DateTime.UtcNow,
        "Liza M.",
        DateTime.UtcNow,
        [
            new PurchaseOrderLineDto(Guid.NewGuid(), Guid.NewGuid(), productName, "NDL-0061", "box", 72, 4, 0, 950.40m, 3801.60m, 48, 72, "Low"),
            new PurchaseOrderLineDto(Guid.NewGuid(), Guid.NewGuid(), "Corned Beef 150g", "CAN-0150", "box", 24, 3, 0, 1140m, 3420m, 0, 24, null),
        ]);

    [Fact]
    public void Build_Po_SubjectRecipientAndCategory()
    {
        var email = PurchaseOrderEmail.Build(Po(), "Mini Grocery");

        email.Subject.Should().Be("Purchase order PO-0233 from Mini Grocery");
        email.ToEmail.Should().Be("orders@luzongrocery.local");
        email.ToName.Should().Be("Luzon Grocery Distributors");
        email.Category.Should().Be(PurchaseOrderEmail.Category);
    }

    [Fact]
    public void Build_Po_HtmlTableHasEveryLineWithQtyUnitCostAndTotal()
    {
        var html = PurchaseOrderEmail.Build(Po(), "Mini Grocery").HtmlBody;

        html.Should().Contain("<table").And.Contain("Pancit Canton Chilimansi 60g").And.Contain("Corned Beef 150g")
            .And.Contain("4 box").And.Contain("3 box").And.Contain("₱950.40").And.Contain("₱3,801.60")
            .And.Contain("₱1,140.00").And.Contain("₱14,976.00")
            .And.Contain("Oct 20, 2026").And.Contain("30-day terms");
    }

    [Fact]
    public void Build_UserText_IsHtmlEncoded()
    {
        var html = PurchaseOrderEmail.Build(Po(productName: "<script>alert(1)</script>", note: "Deliver at the back & ring"), "Mini <b>Grocery</b>").HtmlBody;

        html.Should().NotContain("<script>").And.Contain("&lt;script&gt;")
            .And.NotContain("<b>Grocery</b>").And.Contain("&amp; ring");
    }

    [Fact]
    public void Build_NoTermsOrDate_UsesDefaults()
    {
        var email = PurchaseOrderEmail.Build(Po(terms: null) with { ExpectedDate = null }, "Mini Grocery");

        email.HtmlBody.Should().Contain("As agreed").And.Contain("Not set");
        email.TextBody.Should().Contain("PO total: ₱14,976.00").And.Contain("Payment terms: As agreed");
    }

    [Fact]
    public void Build_SupplierWithoutEmail_Throws()
    {
        var act = () => PurchaseOrderEmail.Build(Po() with { SupplierEmail = null }, "Mini Grocery");

        act.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void Build_LineNotes_AreNotSentToTheSupplier()
    {
        var email = PurchaseOrderEmail.Build(Po(), "Mini Grocery");

        email.HtmlBody.Should().NotContain(">Low<");
    }
}
