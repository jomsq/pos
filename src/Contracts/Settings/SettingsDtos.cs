using System.ComponentModel.DataAnnotations;
using Contracts.Common;

namespace Contracts.Settings;

public sealed record StoreSettingsDto
{
    [Required, StringLength(120)] public string StoreName { get; init; } = "";
    [StringLength(120)] public string OperatorName { get; init; } = "";
    [StringLength(250)] public string Address { get; init; } = "";
    [StringLength(30)] public string VatRegTin { get; init; } = "";
    [StringLength(120)] public string PosProviderName { get; init; } = "";
    [StringLength(60)] public string AccreditationNo { get; init; } = "";
    [StringLength(200)] public string ReceiptFooter { get; init; } = "Thank you, come again!";

    public bool VatRegistered { get; init; } = true;
    public bool PricesIncludeVat { get; init; } = true;
    [Range(0, 1)] public decimal VatRate { get; init; } = 0.12m;
    [Range(0, 1)] public decimal ScPwdRate { get; init; } = 0.20m;
    [Range(0, 1)] public decimal BnpcRate { get; init; } = 0.05m;
    [Range(0, 1)] public decimal ManagerManualDiscountMax { get; init; } = 0.15m;
    [Range(0, 1)] public decimal MarginWarnFloor { get; init; } = 0.06m;

    /// <summary>Shift shortages above this amount need a manager PIN to close.</summary>
    [Range(0, 100_000)] public decimal ShortageApprovalThreshold { get; init; } = 20m;
}

/// <summary>What the sign-in screens show before anyone is signed in: only the store name (it is printed on every receipt).</summary>
public sealed record StoreBrandingDto(string StoreName);

public sealed record PermissionDto(UserRole Role, PermissionKey Key, PermissionMode Mode);

public sealed record UpdatePermissionsRequest([property: Required] IReadOnlyList<PermissionDto> Permissions);

public sealed record UserDto(Guid Id, string DisplayName, string Initials, string? Email, UserRole Role, bool IsActive, DateTime? LastLoginAt);

public sealed record CreateUserRequest(
    [property: Required, StringLength(60)] string DisplayName,
    [property: EmailAddress] string? Email,
    [property: StringLength(100, MinimumLength = 8)] string? Password,
    UserRole Role,
    [property: Required, RegularExpression("^[0-9]{4}$")] string Pin);

public sealed record UpdateUserRequest(
    [property: Required, StringLength(60)] string DisplayName,
    UserRole Role,
    bool IsActive);

public sealed record ResetPinRequest([property: Required, RegularExpression("^[0-9]{4}$")] string Pin);
