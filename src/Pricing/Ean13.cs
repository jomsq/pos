namespace Pricing;

public static class Ean13
{
    /// <summary>Prefix for barcodes the store makes itself (GS1 restricted circulation range).</summary>
    public const string InStorePrefix = "200";

    public static bool IsValid(string? code)
    {
        if (code is null || code.Length != 13 || !code.All(char.IsAsciiDigit))
        {
            return false;
        }

        return CheckDigit(code[..12]) == code[12] - '0';
    }

    /// <summary>
    /// Trims a barcode and turns a 12-digit UPC-A into its EAN-13 form by putting the leading 0 back.
    /// Scanners send UPC-A codes (EAN-13s that start with 0, e.g. "0 769503412177") as 12 digits without that 0.
    /// Only a 12-digit code whose check digit is valid is changed; anything else comes back trimmed, so invalid codes
    /// still fail validation. Blank returns null.
    /// </summary>
    public static string? Normalize(string? code)
    {
        if (string.IsNullOrWhiteSpace(code))
        {
            return null;
        }

        var trimmed = code.Trim();
        return trimmed.Length == 12 && IsValid("0" + trimmed) ? "0" + trimmed : trimmed;
    }

    /// <summary>Check digit for the first 12 digits.</summary>
    public static int CheckDigit(string first12)
    {
        if (first12.Length != 12 || !first12.All(char.IsAsciiDigit))
        {
            throw new ArgumentException("Expected 12 digits.", nameof(first12));
        }

        var sum = 0;
        for (var i = 0; i < 12; i++)
        {
            var digit = first12[i] - '0';
            sum += i % 2 == 0 ? digit : digit * 3;
        }

        return (10 - sum % 10) % 10;
    }

    private static readonly string[] LCodes = ["0001101", "0011001", "0010011", "0111101", "0100011", "0110001", "0101111", "0111011", "0110111", "0001011"];
    private static readonly string[] GCodes = ["0100111", "0110011", "0011011", "0100001", "0011101", "0111001", "0000101", "0010001", "0001001", "0010111"];
    private static readonly string[] RCodes = ["1110010", "1100110", "1101100", "1000010", "1011100", "1001110", "1010000", "1000100", "1001000", "1110100"];
    private static readonly string[] Parity = ["LLLLLL", "LLGLGG", "LLGGLG", "LLGGGL", "LGLLGG", "LGGLLG", "LGGGLL", "LGLGLG", "LGLGGL", "LGGLGL"];

    /// <summary>The 95-module bar pattern ('1' = bar, '0' = space) for a valid EAN-13 code.</summary>
    public static string Encode(string code)
    {
        if (!IsValid(code))
        {
            throw new ArgumentException("Not a valid EAN-13 code.", nameof(code));
        }

        var parity = Parity[code[0] - '0'];
        var sb = new System.Text.StringBuilder(95);
        sb.Append("101");
        for (var i = 1; i <= 6; i++)
        {
            var digit = code[i] - '0';
            sb.Append(parity[i - 1] == 'L' ? LCodes[digit] : GCodes[digit]);
        }

        sb.Append("01010");
        for (var i = 7; i <= 12; i++)
        {
            sb.Append(RCodes[code[i] - '0']);
        }

        sb.Append("101");
        return sb.ToString();
    }

    /// <summary>In-store code: "200" + 9-digit sequence + check digit.</summary>
    public static string InStore(long sequence)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(sequence);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(sequence, 999_999_999L);
        var first12 = InStorePrefix + sequence.ToString("D9");
        return first12 + CheckDigit(first12);
    }
}
