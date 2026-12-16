using System.Text.Encodings.Web;
using System.Text.Json;

namespace Wydatki;

public sealed class JsonStore
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    public ExpenseData Load(string path)
    {
        if (!File.Exists(path))
        {
            return new ExpenseData();
        }

        var data = JsonSerializer.Deserialize<ExpenseData>(File.ReadAllText(path), Options)
            ?? throw new InvalidDataException("Plik danych nie zawiera obiektu JSON.");
        Validate(data);
        data.Budgets = new Dictionary<string, decimal>(data.Budgets, StringComparer.OrdinalIgnoreCase);
        data.ExchangeRates = new Dictionary<string, decimal>(data.ExchangeRates, StringComparer.OrdinalIgnoreCase);
        return data;
    }

    public void Save(string path, ExpenseData data)
    {
        Validate(data);
        var fullPath = Path.GetFullPath(path);
        Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
        var temporaryPath = fullPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temporaryPath, JsonSerializer.Serialize(data, Options));
            File.Move(temporaryPath, fullPath, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporaryPath))
            {
                File.Delete(temporaryPath);
            }
        }
    }

    private static void Validate(ExpenseData data)
    {
        if (data.Transactions is null || data.RecurringExpenses is null || data.Residents is null || data.ImportedFiles is null || data.Categories is null ||
            data.Rules is null || data.Budgets is null || data.ExchangeRates is null)
        {
            throw new InvalidDataException("Plik danych zawiera puste kolekcje (null).");
        }

        if (data.Categories.Any(string.IsNullOrWhiteSpace) ||
            data.Categories.Distinct(StringComparer.OrdinalIgnoreCase).Count() != data.Categories.Count ||
            !data.Categories.Contains(ExpenseData.Uncategorized, StringComparer.OrdinalIgnoreCase) ||
            data.Transactions.Any(transaction => transaction is null ||
                !ExpenseService.IsCurrency(transaction.Currency) || string.IsNullOrWhiteSpace(transaction.Description)) ||
            data.ImportedFiles.Any(string.IsNullOrWhiteSpace) ||
            data.Rules.Any(rule => rule is null || string.IsNullOrWhiteSpace(rule.Contains) ||
                !data.Categories.Contains(rule.Category, StringComparer.OrdinalIgnoreCase)) ||
            data.Budgets.Any(budget => budget.Value < 0 ||
                !data.Categories.Contains(budget.Key, StringComparer.OrdinalIgnoreCase)) ||
            data.ExchangeRates.Any(rate => !ExpenseService.IsCurrency(rate.Key) || rate.Value <= 0) ||
            !data.ExchangeRates.Any(rate => rate.Key.Equals("PLN", StringComparison.OrdinalIgnoreCase) && rate.Value == 1m))
        {
            throw new InvalidDataException("Plik danych zawiera nieprawidłowe transakcje lub konfigurację.");
        }

        if (data.RecurringExpenses.Any(expense => expense is null || expense.Id == Guid.Empty ||
            string.IsNullOrWhiteSpace(expense.Name) || expense.Amount <= 0 ||
            !ExpenseService.IsCurrency(expense.Currency) || !Enum.IsDefined(expense.Frequency) ||
            !data.Categories.Contains(expense.Category, StringComparer.OrdinalIgnoreCase) ||
            (expense.End.HasValue && expense.End.Value < expense.Start)) ||
            data.RecurringExpenses.Select(expense => expense.Id).Distinct().Count() != data.RecurringExpenses.Count)
            throw new InvalidDataException("Plik danych zawiera nieprawidłowe wydatki cykliczne.");

        var cycles = data.RecurringExpenses.ToDictionary(expense => expense.Id);
        var covered = new HashSet<(Guid Id, int Year, int Month)>();
        foreach (var transaction in data.Transactions)
        {
            if (transaction.RecurringExpenseId is null && transaction.RecurringCategory is null) continue;
            if (transaction.RecurringExpenseId is not { } id || transaction.RecurringCategory is null ||
                transaction.Amount >= 0 || !cycles.TryGetValue(id, out var expense) ||
                !expense.Category.Equals(transaction.RecurringCategory, StringComparison.OrdinalIgnoreCase) ||
                !covered.Add((id, transaction.Date.Year, transaction.Date.Month)))
                throw new InvalidDataException("Plik danych zawiera nieprawidłowe powiązania transakcji z cyklami.");
        }

        if (data.Residents.Any(resident => string.IsNullOrWhiteSpace(resident) || resident != resident.Trim() || resident.Contains(';') || resident.Contains('=')) ||
            data.Residents.Distinct(StringComparer.OrdinalIgnoreCase).Count() != data.Residents.Count ||
            data.Transactions.Any(transaction =>
                (transaction.Payer is not null && !data.Residents.Contains(transaction.Payer, StringComparer.OrdinalIgnoreCase)) ||
                (transaction.Shares is not null && (transaction.Shares.Any(share => share is null || share.Weight <= 0 ||
                    !data.Residents.Contains(share.Resident, StringComparer.OrdinalIgnoreCase)) ||
                    transaction.Shares.Select(share => share.Resident).Distinct(StringComparer.OrdinalIgnoreCase).Count() != transaction.Shares.Count))))
            throw new InvalidDataException("Plik danych zawiera nieprawidłowych domowników lub podział wydatków.");
    }
}
