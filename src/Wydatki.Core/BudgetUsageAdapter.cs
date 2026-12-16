using System.Globalization;
using System.Numerics;

namespace Wydatki;

public sealed class BudgetUsageAdapter(CategoryTotal total)
{
    public decimal? Percent
    {
        get
        {
            if (total.Budget is not > 0)
            {
                return null;
            }

            try
            {
                return total.Amount / total.Budget.Value * 100m;
            }
            catch (OverflowException)
            {
                return null;
            }
        }
    }

    public string Label
    {
        get
        {
            if (total.Budget is not > 0)
            {
                return total.Budget == 0 ? "— (budżet 0 PLN)" : "—";
            }

            var numerator = ScaledInteger(total.Amount) * 100;
            var denominator = ScaledInteger(total.Budget.Value);
            var rounded = BigInteger.DivRem(numerator, denominator, out var remainder);
            if (BigInteger.Abs(remainder) * 2 >= denominator)
            {
                rounded += numerator.Sign;
            }

            return $"{rounded.ToString(CultureInfo.InvariantCulture)}%";
        }
    }

    public decimal BarWidth
    {
        get
        {
            if (Percent is decimal percent)
            {
                return Math.Clamp(percent, 0m, 100m);
            }

            return total.IsOverBudget ? 100m : 0m;
        }
    }

    public string? Color => !total.Budget.HasValue ? null : total.IsOverBudget ? "red"
        : total.Budget is > 0 && ScaledInteger(total.Amount) * 5 >= ScaledInteger(total.Budget.Value) * 4
            ? "yellow" : "green";

    private static BigInteger ScaledInteger(decimal value)
    {
        var bits = decimal.GetBits(value);
        var mantissa = (BigInteger)(uint)bits[0] + ((BigInteger)(uint)bits[1] << 32)
            + ((BigInteger)(uint)bits[2] << 64);
        var scale = (bits[3] >> 16) & 0xff;
        var scaled = mantissa * BigInteger.Pow(10, 28 - scale);
        return bits[3] < 0 ? -scaled : scaled;
    }
}
