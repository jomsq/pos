using Contracts.EServices;

namespace Pricing;

/// <summary>Money movements of one e-service. Collect/Give are drawer cash in/out; WalletDelta changes the wallet.</summary>
public sealed record EServiceFigures(decimal Fee, decimal Margin, decimal Collect, decimal Give, WalletKind Wallet, decimal WalletDelta)
{
    public decimal DrawerDelta => Collect - Give;
}

public static class EServiceMath
{
    /// <summary>Regular load amounts offered at the counter.</summary>
    public static readonly IReadOnlyList<decimal> RegularLoadAmounts = [10m, 15m, 20m, 30m, 50m, 100m, 300m, 500m];

    /// <summary>GCash cash in/out fee: feePer500 for every started ₱500 (₱10 per ₱500 by default).</summary>
    public static decimal CashInOutFee(decimal amount, decimal feePer500) =>
        amount <= 0 ? 0m : Math.Ceiling(amount / 500m) * feePer500;

    /// <summary>
    /// Cash in: collect amount + fee; store GCash goes down by the amount.
    /// Cash out: store GCash goes up by the amount; give amount − fee (Deduct) or give amount and collect the fee (OnTop).
    /// Load: collect the price; the load wallet pays price × (1 − margin) and the difference is the store's margin.
    /// Bills: collect amount + biller fee; the bills wallet goes down by the amount.
    /// </summary>
    public static EServiceFigures Calculate(
        EServiceType type, decimal amount, decimal feePer500, decimal loadMargin,
        CashOutFeeMode feeMode = CashOutFeeMode.Deduct, decimal billerFee = 0m)
    {
        switch (type)
        {
            case EServiceType.CashIn:
                {
                    var fee = CashInOutFee(amount, feePer500);
                    return new EServiceFigures(fee, 0m, amount + fee, 0m, WalletKind.StoreGCash, -amount);
                }

            case EServiceType.CashOut:
                {
                    var fee = CashInOutFee(amount, feePer500);
                    return feeMode == CashOutFeeMode.Deduct
                        ? new EServiceFigures(fee, 0m, 0m, amount - fee, WalletKind.StoreGCash, amount)
                        : new EServiceFigures(fee, 0m, fee, amount, WalletKind.StoreGCash, amount);
                }

            case EServiceType.Load:
                {
                    var cost = CartCalculator.Round(amount * (1 - loadMargin));
                    return new EServiceFigures(0m, amount - cost, amount, 0m, WalletKind.Load, -cost);
                }

            case EServiceType.Bills:
                return new EServiceFigures(billerFee, 0m, amount + billerFee, 0m, WalletKind.Bills, -amount);

            default:
                throw new ArgumentOutOfRangeException(nameof(type));
        }
    }

    /// <summary>Store income from one e-service: fees plus load margin.</summary>
    public static decimal Income(EServiceFigures f) => f.Fee + f.Margin;

    /// <summary>Network from a PH mobile number's prefix (e.g. 0917 → Globe/TM). Null when unknown; the cashier can change it.</summary>
    public static MobileNetwork? NetworkFromNumber(string? number)
    {
        var digits = new string((number ?? "").Where(char.IsAsciiDigit).ToArray());
        if (digits.StartsWith("63", StringComparison.Ordinal) && digits.Length == 12)
        {
            digits = "0" + digits[2..];
        }

        if (digits.Length != 11 || !digits.StartsWith("09", StringComparison.Ordinal))
        {
            return null;
        }

        var prefix = digits[..4];
        if (Gomo.Contains(prefix)) return MobileNetwork.Gomo;
        if (Dito.Contains(prefix)) return MobileNetwork.Dito;
        if (Globe.Contains(prefix)) return MobileNetwork.GlobeTm;
        if (Smart.Contains(prefix)) return MobileNetwork.SmartTnt;
        return null;
    }

    private static readonly HashSet<string> Globe =
        ["0905", "0906", "0915", "0916", "0917", "0926", "0927", "0935", "0936", "0937", "0945", "0953", "0954", "0955", "0956", "0965", "0966", "0967", "0975", "0977", "0978", "0979", "0995", "0996", "0997"];

    private static readonly HashSet<string> Smart =
        ["0907", "0908", "0909", "0910", "0911", "0912", "0913", "0914", "0918", "0919", "0920", "0921", "0922", "0923", "0924", "0925", "0928", "0929", "0930", "0931", "0932", "0933", "0934", "0938", "0939", "0940", "0941", "0942", "0943", "0944", "0946", "0947", "0948", "0949", "0950", "0951", "0960", "0961", "0963", "0964", "0968", "0969", "0970", "0971", "0973", "0974", "0981", "0989", "0992", "0998", "0999"];

    private static readonly HashSet<string> Dito = ["0895", "0896", "0897", "0898", "0991", "0993", "0994"];

    private static readonly HashSet<string> Gomo = ["0976"];
}
