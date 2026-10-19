using Contracts.Common;

namespace Application.Common;

/// <summary>Who may read counter data: a counter sees its own terminal, the back office needs ViewReports.</summary>
public static class AccessScope
{
    /// <summary>
    /// At a counter (the token has a terminal) the role needs <paramref name="counterKey"/> not Denied, and the
    /// result is that terminal: data is limited to it. In the back office (no terminal) the role needs ViewReports,
    /// and the result is null: any terminal may be read.
    /// </summary>
    public static async Task<Guid?> CounterOrReportsAsync(
        this IPermissionService permissions, ICurrentUser currentUser, PermissionKey counterKey, CancellationToken ct)
    {
        if (currentUser.TokenTerminalId is { } terminalId)
        {
            await permissions.RequireAnyAsync([counterKey], allowPin: true, ct);
            return terminalId;
        }

        await permissions.RequireAnyAsync([PermissionKey.ViewReports], allowPin: true, ct);
        return null;
    }

    /// <summary>The digits of an SI search ("418", "00000418", "SI 00000418", "SI-00000418"), or null when there are none.</summary>
    public static long? ParseDocumentNumber(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        var digits = new string(text.Where(char.IsAsciiDigit).ToArray());
        return digits.Length is > 0 and <= 18 ? long.Parse(digits, System.Globalization.CultureInfo.InvariantCulture) : null;
    }
}
