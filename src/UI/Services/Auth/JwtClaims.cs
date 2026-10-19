using System.Security.Claims;
using System.Text;
using System.Text.Json;
using Contracts.Common;

namespace UI.Services.Auth;

/// <summary>Reads the claims from a JWT payload (no signature check: the API validates tokens).</summary>
public static class JwtClaims
{
    public const string Subject = "sub";
    public const string Name = "name";
    public const string Role = "role";
    public const string TerminalId = "terminal_id";
    public const string Expires = "exp";

    private const string LongRole = "http://schemas.microsoft.com/ws/2008/06/identity/claims/role";
    private const string LongName = "http://schemas.xmlsoap.org/ws/2005/05/identity/claims/name";
    private const string LongId = "http://schemas.xmlsoap.org/ws/2005/05/identity/claims/nameidentifier";

    public static ClaimsPrincipal? ToPrincipal(string? token)
    {
        var claims = Parse(token);
        if (claims is null)
        {
            return null;
        }

        var identity = new ClaimsIdentity(claims, "jwt", Name, Role);
        return new ClaimsPrincipal(identity);
    }

    public static DateTimeOffset? ExpiresAt(string? token)
    {
        var exp = Parse(token)?.FirstOrDefault(c => c.Type == Expires)?.Value;
        return long.TryParse(exp, out var seconds) ? DateTimeOffset.FromUnixTimeSeconds(seconds) : null;
    }

    public static List<Claim>? Parse(string? token)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            return null;
        }

        var parts = token.Split('.');
        if (parts.Length < 2)
        {
            return null;
        }

        try
        {
            var json = Encoding.UTF8.GetString(Base64UrlDecode(parts[1]));
            using var doc = JsonDocument.Parse(json);
            var claims = new List<Claim>();
            foreach (var property in doc.RootElement.EnumerateObject())
            {
                var type = property.Name switch
                {
                    LongRole => Role,
                    LongName => Name,
                    LongId => Subject,
                    _ => property.Name,
                };

                if (property.Value.ValueKind == JsonValueKind.Array)
                {
                    claims.AddRange(property.Value.EnumerateArray().Select(v => new Claim(type, ValueOf(v))));
                }
                else
                {
                    claims.Add(new Claim(type, ValueOf(property.Value)));
                }
            }

            return claims;
        }
        catch (Exception ex) when (ex is FormatException or JsonException or ArgumentException)
        {
            return null;
        }
    }

    public static Guid? UserId(this ClaimsPrincipal user) =>
        Guid.TryParse(user.FindFirst(Subject)?.Value, out var id) ? id : null;

    public static Guid? TerminalIdOf(this ClaimsPrincipal user) =>
        Guid.TryParse(user.FindFirst(TerminalId)?.Value, out var id) ? id : null;

    public static UserRole? RoleOf(this ClaimsPrincipal user) =>
        Enum.TryParse<UserRole>(user.FindFirst(Role)?.Value, ignoreCase: true, out var role) ? role : null;

    public static string DisplayName(this ClaimsPrincipal user) => user.FindFirst(Name)?.Value ?? "";

    /// <summary>"Ana R." becomes "AR".</summary>
    public static string Initials(string name)
    {
        var letters = name.Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Where(w => char.IsLetter(w[0]))
            .Take(2)
            .Select(w => char.ToUpperInvariant(w[0]));
        var result = new string(letters.ToArray());
        return result.Length > 0 ? result : "?";
    }

    private static string ValueOf(JsonElement value) => value.ValueKind == JsonValueKind.String ? value.GetString() ?? "" : value.GetRawText();

    private static byte[] Base64UrlDecode(string input)
    {
        var s = input.Replace('-', '+').Replace('_', '/');
        s = (s.Length % 4) switch
        {
            2 => s + "==",
            3 => s + "=",
            _ => s,
        };
        return Convert.FromBase64String(s);
    }
}
