using System.ComponentModel.DataAnnotations;

namespace Contracts.Inventory;

public sealed record SupplierDto(
    Guid Id,
    string Name,
    string? CategoriesNote,
    string? Phone,
    string? Email,
    string? DeliveryDays,
    string? PaymentTerms,
    string? Notes,
    bool IsActive,
    int OpenPoCount);

public sealed record SaveSupplierRequest
{
    [Required, StringLength(120)] public string Name { get; init; } = "";
    [StringLength(200)] public string? CategoriesNote { get; init; }
    [StringLength(40)] public string? Phone { get; init; }
    [EmailAddress, StringLength(200)] public string? Email { get; init; }

    /// <summary>Free text, e.g. "Tue + Fri".</summary>
    [StringLength(60)] public string? DeliveryDays { get; init; }

    /// <summary>Free text, e.g. "30-day terms" or "Cash on delivery".</summary>
    [StringLength(60)] public string? PaymentTerms { get; init; }

    [StringLength(500)] public string? Notes { get; init; }
    public bool IsActive { get; init; } = true;
}
