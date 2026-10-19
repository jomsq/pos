using System.Globalization;
using Contracts.EServices;
using Domain.Entities;

namespace Application.EServices;

/// <summary>Small pure helpers for e-services: number checks, labels and wallet display.</summary>
public static class EServiceRules
{
    /// <summary>The 11 digits of a PH mobile number ("0917 123 4567", "+63 917…"), or null when it isn't one.</summary>
    public static string? NormalizeMobile(string? number)
    {
        var digits = new string((number ?? "").Where(char.IsAsciiDigit).ToArray());
        if (digits.StartsWith("63", StringComparison.Ordinal) && digits.Length == 12)
        {
            digits = "0" + digits[2..];
        }

        return digits.Length == 11 && digits.StartsWith("09", StringComparison.Ordinal) ? digits : null;
    }

    /// <summary>"09170004821" → "0917 *** 4821".</summary>
    public static string? MaskNumber(string? number) =>
        NormalizeMobile(number) is { } d ? $"{d[..4]} *** {d[7..]}" : null;

    public static string Peso(decimal amount) => "₱" + amount.ToString("N2", CultureInfo.InvariantCulture);

    public static string DefaultWalletName(WalletKind kind) => kind switch
    {
        WalletKind.StoreGCash => "Store GCash",
        WalletKind.Load => "Load wallet",
        _ => "Bills wallet",
    };

    /// <summary>How the "not enough balance" message names a wallet.</summary>
    public static string BalanceName(WalletKind kind) => kind switch
    {
        WalletKind.StoreGCash => "GCash",
        WalletKind.Load => "load wallet",
        _ => "bills wallet",
    };

    public static decimal LowThreshold(EServiceSettings s, WalletKind kind) => kind switch
    {
        WalletKind.StoreGCash => s.GCashLowThreshold,
        WalletKind.Load => s.LoadLowThreshold,
        _ => s.BillsLowThreshold,
    };

    public static WalletDto ToDto(Wallet w, EServiceSettings s) => new(
        w.Kind,
        w.Name,
        w.Kind == WalletKind.StoreGCash ? MaskNumber(s.StoreGCashNumber) : null,
        w.Balance,
        LowThreshold(s, w.Kind),
        w.UpdatedAt);
}
