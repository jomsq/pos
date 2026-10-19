using Contracts.EServices;
using UI.Services;

namespace UI.Features.EServices;

/// <summary>Wallet top up / withdraw / correction fields; the rules come from <see cref="WalletChangeRequest"/>.</summary>
public sealed class WalletChangeForm
{
    public string AmountText { get; set; } = "";

    public string Note { get; set; } = "";

    public decimal? Amount => Fmt.ParseDecimal(AmountText) is { } v ? decimal.Round(v, 2) : null;

    public WalletChangeRequest ToRequest(WalletMovementType type, string? approvalToken = null) =>
        new(type, Amount ?? 0m, Note.Trim(), approvalToken);

    /// <summary>How much the balance moves: + for a top up, − for a withdrawal, new − old for a correction.</summary>
    public decimal Delta(WalletMovementType type, decimal balance) => type switch
    {
        WalletMovementType.TopUp => Amount ?? 0m,
        WalletMovementType.Withdraw => -(Amount ?? 0m),
        _ => (Amount ?? balance) - balance,
    };
}
