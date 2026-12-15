namespace Wydatki;

public sealed record Transaction(DateOnly Date, decimal Amount, string Currency, string Description)
{
    public string? Payer { get; init; }
    public List<HouseholdShare>? Shares { get; init; }
}
public sealed record HouseholdShare(string Resident, decimal Weight);
public sealed record ResidentBalance(string Resident, decimal Paid, decimal Owed)
{
    public decimal Balance => Paid - Owed;
}
public sealed record SettlementTransfer(string From, string To, decimal Amount);
public sealed record SettlementResult(IReadOnlyList<ResidentBalance> Residents,
    IReadOnlyList<SettlementTransfer> Transfers, int SkippedCount, decimal SkippedAmount);
public sealed record CategoryRule(string Contains, string Category);

public sealed class ExpenseData
{
    public const string Uncategorized = "Bez kategorii";

    public List<Transaction> Transactions { get; set; } = [];
    public List<string> Residents { get; set; } = [];
    public List<string> ImportedFiles { get; set; } = [];
    public List<string> Categories { get; set; } = [Uncategorized];
    public List<CategoryRule> Rules { get; set; } = [];
    public Dictionary<string, decimal> Budgets { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, decimal> ExchangeRates { get; set; } = new(StringComparer.OrdinalIgnoreCase)
    {
        ["PLN"] = 1m,
        ["EUR"] = 4.50m,
        ["USD"] = 4.00m,
        ["GBP"] = 5.00m
    };
}

public sealed record ImportError(int LineNumber, string Message);
public sealed record ImportResult(int ImportedCount, bool AlreadyImported, IReadOnlyList<ImportError> Errors);
public sealed record CategoryTotal(string Category, decimal Amount, decimal? Budget)
{
    public bool IsOverBudget => Budget.HasValue && Amount > Budget.Value;
    public decimal? BudgetUsagePercent => Budget is > 0 ? Amount / Budget.Value * 100m : null;
    public string BudgetUsageLabel => BudgetUsagePercent.HasValue
        ? $"{decimal.Round(BudgetUsagePercent.Value, 0, MidpointRounding.AwayFromZero).ToString(System.Globalization.CultureInfo.InvariantCulture)}%"
        : Budget == 0 ? "— (budżet 0 PLN)" : "—";
    public decimal BudgetBarWidth => BudgetUsagePercent.HasValue
        ? Math.Clamp(BudgetUsagePercent.Value, 0m, 100m) : IsOverBudget ? 100m : 0m;
    public string? BudgetUsageColor => !Budget.HasValue ? null : IsOverBudget ? "red"
        : Budget is > 0 && Amount >= Budget.Value * 0.8m ? "yellow" : "green";
}
