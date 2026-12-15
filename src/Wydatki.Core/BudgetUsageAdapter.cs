using System.Globalization;

namespace Wydatki;

public sealed class BudgetUsageAdapter(CategoryTotal total)
{
    public decimal? Percent => total.Budget is > 0 ? total.Amount / total.Budget.Value * 100m : null;

    public string Label => Percent.HasValue
        ? $"{decimal.Round(Percent.Value, 0, MidpointRounding.AwayFromZero).ToString(CultureInfo.InvariantCulture)}%"
        : total.Budget == 0 ? "— (budżet 0 PLN)" : "—";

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
        : total.Budget is > 0 && total.Amount >= total.Budget.Value * 0.8m ? "yellow" : "green";
}
