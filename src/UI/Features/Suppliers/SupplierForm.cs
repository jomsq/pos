using Contracts.Inventory;

namespace UI.Features.Suppliers;

/// <summary>Supplier dialog fields; names match <see cref="SaveSupplierRequest"/>.</summary>
public sealed class SupplierForm
{
    public string Name { get; set; } = "";

    public string? CategoriesNote { get; set; }

    public string? Phone { get; set; }

    public string? Email { get; set; }

    public string? DeliveryDays { get; set; }

    public string? PaymentTerms { get; set; }

    public string? Notes { get; set; }

    public bool IsActive { get; set; } = true;

    public static SupplierForm From(SupplierDto s) => new()
    {
        Name = s.Name,
        CategoriesNote = s.CategoriesNote,
        Phone = s.Phone,
        Email = s.Email,
        DeliveryDays = s.DeliveryDays,
        PaymentTerms = s.PaymentTerms,
        Notes = s.Notes,
        IsActive = s.IsActive,
    };

    public SaveSupplierRequest ToRequest() => new()
    {
        Name = Name.Trim(),
        CategoriesNote = Clean(CategoriesNote),
        Phone = Clean(Phone),
        Email = Clean(Email),
        DeliveryDays = Clean(DeliveryDays),
        PaymentTerms = Clean(PaymentTerms),
        Notes = Clean(Notes),
        IsActive = IsActive,
    };

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
