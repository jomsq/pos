using System.Security.Cryptography;
using System.Text;

namespace Application.Common;

public static class SecureTokens
{
    /// <summary>A random 32-byte, URL-safe token.</summary>
    public static string Create()
    {
        var bytes = RandomNumberGenerator.GetBytes(32);
        return Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }

    /// <summary>SHA-256 hex hash used to store tokens and keys.</summary>
    public static string Hash(string value) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
}
