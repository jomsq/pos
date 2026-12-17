using Contracts.Catalog;
using Contracts.Common;
using FluentValidation;
using Pricing;

namespace Application.Catalog;

/// <summary>Shape rules for a product. Uniqueness against the database is checked by the service (409).</summary>
public sealed class SaveProductRequestValidator : AbstractValidator<SaveProductRequest>
{
    public const int MaxTiers = 5;

    public SaveProductRequestValidator()
    {
        RuleFor(x => x.Name).NotEmpty().MaximumLength(120);
        RuleFor(x => x.Sku).NotEmpty().MaximumLength(40);
        RuleFor(x => x.BaseUnit).NotEmpty().MaximumLength(20);
        RuleFor(x => x.RetailPrice).GreaterThan(0);
        RuleFor(x => x.CostPrice).GreaterThanOrEqualTo(0);

        RuleFor(x => x.Barcode)
            .Must(c => Ean13.IsValid(Ean13.Normalize(c))).WithMessage("Barcode must be a valid EAN-13 (13 digits with a correct check digit) or UPC-A (12 digits).")
            .When(x => !string.IsNullOrWhiteSpace(x.Barcode));

        RuleForEach(x => x.Units).ChildRules(unit =>
        {
            unit.RuleFor(u => u.Name).NotEmpty().MaximumLength(40);
            unit.RuleFor(u => u.QtyInBase).GreaterThan(0);
            unit.RuleFor(u => u.Barcode)
                .Must(c => Ean13.IsValid(Ean13.Normalize(c))).WithMessage("Unit barcode must be a valid EAN-13 or UPC-A.")
                .When(u => !string.IsNullOrWhiteSpace(u.Barcode));
        });

        RuleFor(x => x.Units)
            .Must(units => units.Select(u => u.Name.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).Count() == units.Count)
            .WithMessage("Unit names must be unique.");

        RuleFor(x => x)
            .Must(HaveDistinctBarcodes).WithName("Barcode")
            .WithMessage("The product and its units must have different barcodes.");

        RuleFor(x => x.Tiers)
            .Must(t => t.Count <= MaxTiers).WithMessage($"A product can have at most {MaxTiers} price tiers.")
            .Must(t => t.Select(x => x.Position).Distinct().Count() == t.Count).WithMessage("Tier positions must be unique.")
            .Must(t => t.Select(x => x.Name.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).Count() == t.Count)
            .WithMessage("Tier names must be unique.");

        RuleForEach(x => x.Tiers).ChildRules(tier =>
        {
            tier.RuleFor(t => t.Name).NotEmpty().MaximumLength(60)
                .Must(n => !string.Equals(n.Trim(), TierResolver.RetailOverride, StringComparison.OrdinalIgnoreCase))
                .WithMessage("\"Retail\" is reserved and cannot be a tier name.");
            tier.RuleFor(t => t.Position).InclusiveBetween(1, MaxTiers);
            tier.RuleFor(t => t.Price).GreaterThan(0);
            tier.RuleFor(t => t.MinQty)
                .NotNull().WithMessage("A minimum-quantity tier needs a minimum quantity.")
                .GreaterThan(0)
                .When(t => t.Mode == TierMode.MinQty);
        });
    }

    /// <summary>Every non-empty barcode in the request (product and units), as stored: trimmed, UPC-A as EAN-13.</summary>
    public static IReadOnlyList<string> Barcodes(SaveProductRequest request) =>
        new[] { request.Barcode }.Concat(request.Units.Select(u => u.Barcode))
            .Select(Ean13.Normalize)
            .OfType<string>()
            .ToList();

    private static bool HaveDistinctBarcodes(SaveProductRequest request)
    {
        var codes = Barcodes(request);
        return codes.Distinct().Count() == codes.Count;
    }
}

public sealed class SaveCategoryRequestValidator : AbstractValidator<SaveCategoryRequest>
{
    public SaveCategoryRequestValidator()
    {
        RuleFor(x => x.Name).NotEmpty().MaximumLength(60);
    }
}

public sealed class BulkCategoryRequestValidator : AbstractValidator<BulkCategoryRequest>
{
    public const int MaxProducts = 1000;

    public BulkCategoryRequestValidator()
    {
        RuleFor(x => x.ProductIds).NotEmpty().WithMessage("Pick at least one product.")
            .Must(ids => ids.Count <= MaxProducts).WithMessage($"Change at most {MaxProducts} products at a time.")
            .Must(ids => !ids.Contains(Guid.Empty)).WithMessage("Product ids must not be empty.");
    }
}
