using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace Wydatki;

public sealed record Transaction(DateOnly Date, decimal Amount, string Currency, string Description)
{
    private static readonly Regex RefundWord = new(@"\bzwrot(?:u|y)?\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? RefundOverride { get; init; }
    [JsonIgnore]
    public bool IsRefund => Amount > 0 && (RefundOverride ?? RefundWord.IsMatch(Description));
    [JsonIgnore]
    public bool IsExpense => Amount < 0 || IsRefund;
    public Guid? RecurringExpenseId { get; init; }
    public string? RecurringCategory { get; init; }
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
public enum Recurrence { Monthly, Yearly }
public sealed record RecurringExpense(Guid Id, string Name, decimal Amount, string Currency,
    string Category, [property: JsonRequired] Recurrence Frequency,
    [property: JsonRequired] DateOnly Start, DateOnly? End = null);

public sealed class ExpenseData
{
    public const string Uncategorized = "Bez kategorii";

    public List<Transaction> Transactions { get; set; } = [];
    public List<RecurringExpense> RecurringExpenses { get; set; } = [];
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
}
