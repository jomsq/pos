using System.ComponentModel.DataAnnotations;

namespace Application.Common;

public sealed class JwtOptions
{
    public const string Section = "Jwt";

    [Required, MinLength(32)]
    public string Key { get; set; } = "";

    [Required]
    public string Issuer { get; set; } = "";

    [Required]
    public string Audience { get; set; } = "";

    [Range(1, 1440)]
    public int AccessTokenMinutes { get; set; } = 30;

    [Range(1, 365)]
    public int RefreshTokenDays { get; set; } = 14;
}
