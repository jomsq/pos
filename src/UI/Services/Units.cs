namespace UI.Services;

/// <summary>Unit labels for quantities ("12 pcs", "1 can", "5 kg").</summary>
public static class Units
{
    public static string Plural(string unit, decimal qty)
    {
        var u = unit.Trim();
        if (qty == 1 || u.Length == 0 || Services.Counter.CartState.IsWeighedUnit(u) || u.EndsWith('s'))
        {
            return u;
        }

        return u.EndsWith('x') || u.EndsWith("ch", StringComparison.Ordinal) || u.EndsWith("sh", StringComparison.Ordinal) ? u + "es" : u + "s";
    }
}
