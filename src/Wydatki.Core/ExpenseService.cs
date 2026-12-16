using System.Globalization;

namespace Wydatki;

public sealed class ExpenseService(ExpenseData data)
{
    public string AddCategory(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        name = name.Trim();
        var existing = data.Categories.FirstOrDefault(category => category.Equals(name, StringComparison.OrdinalIgnoreCase));
        if (existing is not null)
        {
            return existing;
        }

        data.Categories.Add(name);
        return name;
    }

    public void AddRule(string contains, string category)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(contains);
        data.Rules.Add(new CategoryRule(contains.Trim(), AddCategory(category)));
    }

    public void SetBudget(string category, decimal amount)
    {
        if (amount < 0)
        {
            throw new ArgumentException("Budżet nie może być ujemny.");
        }

        data.Budgets[AddCategory(category)] = amount;
    }

    public void SetRate(string currency, decimal rate)
    {
        currency = currency.Trim().ToUpperInvariant();
        if (!IsCurrency(currency) || rate <= 0 || (currency == "PLN" && rate != 1m))
        {
            throw new ArgumentException("Kurs musi być dodatni, kod waluty trzyliterowy, a kurs PLN równy 1.");
        }

        data.ExchangeRates[currency] = rate;
    }

    public void RemoveCategory(string name)
    {
        if (name.Equals(ExpenseData.Uncategorized, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("Nie można usunąć kategorii Bez kategorii.");
        }

        data.Categories.RemoveAll(category => category.Equals(name, StringComparison.OrdinalIgnoreCase));
        data.Rules.RemoveAll(rule => rule.Category.Equals(name, StringComparison.OrdinalIgnoreCase));
        data.Budgets.Remove(name);
        for (var index = 0; index < data.RecurringExpenses.Count; index++)
            if (data.RecurringExpenses[index].Category.Equals(name, StringComparison.OrdinalIgnoreCase))
                data.RecurringExpenses[index] = data.RecurringExpenses[index] with { Category = ExpenseData.Uncategorized };
        for (var index = 0; index < data.Transactions.Count; index++)
            if (string.Equals(data.Transactions[index].RecurringCategory, name, StringComparison.OrdinalIgnoreCase))
                data.Transactions[index] = data.Transactions[index] with { RecurringCategory = ExpenseData.Uncategorized };
    }

    public void RemoveRule(int index)
    {
        if (index < 0 || index >= data.Rules.Count)
        {
            throw new ArgumentException("Reguła nie istnieje. Odśwież ustawienia.");
        }

        data.Rules.RemoveAt(index);
    }

    public void RemoveBudget(string category) => data.Budgets.Remove(category);

    public void SetRefund(int number, bool refund)
    {
        if (number < 1 || number > data.Transactions.Count)
            throw new ArgumentException("Nieprawidłowy numer transakcji. Odśwież listę.");
        if (data.Transactions[number - 1].Amount <= 0)
            throw new ArgumentException("Zwrot można oznaczyć lub odznaczyć tylko dla dodatniej kwoty.");
        data.Transactions[number - 1] = data.Transactions[number - 1] with { RefundOverride = refund };
    }

    public void RemoveRate(string currency)
    {
        if (currency.Equals("PLN", StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException("Nie można usunąć kursu PLN.");
        }

        data.ExchangeRates.Remove(currency);
    }

    public string CategoryFor(Transaction transaction) =>
        (new RecurringExpenseService(data).IsActive(transaction) ? transaction.RecurringCategory : null) ?? data.Rules.FirstOrDefault(rule =>
        transaction.Description.Contains(rule.Contains, StringComparison.OrdinalIgnoreCase))?.Category
        ?? ExpenseData.Uncategorized;

    public IReadOnlyList<Transaction> Transactions(int year, int month, string? category = null)
    {
        _ = new DateOnly(year, month, 1);
        var recurring = new RecurringExpenseService(data);
        return data.Transactions.Where(transaction => transaction.Date.Year == year && transaction.Date.Month == month)
            .Select(recurring.ForPresentation).Concat(recurring.PendingOccurrences(year, month))
            .Where(transaction =>
                (string.IsNullOrWhiteSpace(category) || CategoryFor(transaction).Equals(category, StringComparison.OrdinalIgnoreCase)))
            .OrderByDescending(transaction => transaction.Date).ToList();
    }

    public IReadOnlyList<CategoryTotal> Report(int year, int month)
    {
        return TotalsFor(Transactions(year, month));
    }

    public IReadOnlyList<CategoryTotal> TotalsFor(IEnumerable<Transaction> transactions)
    {
        var totals = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);
        foreach (var transaction in transactions.Where(transaction => transaction.IsExpense))
        {
            if (!data.ExchangeRates.TryGetValue(transaction.Currency, out var rate))
            {
                throw new InvalidDataException($"Brak kursu waluty {transaction.Currency}. Ustaw go poleceniem rate.");
            }

            var category = CategoryFor(transaction);
            totals[category] = totals.GetValueOrDefault(category) + (-transaction.Amount * rate);
        }

        foreach (var category in data.Budgets.Keys)
        {
            totals.TryAdd(category, 0m);
        }

        return totals.OrderBy(total => total.Key, StringComparer.OrdinalIgnoreCase)
            .Select(total => new CategoryTotal(total.Key, decimal.Round(total.Value, 2, MidpointRounding.AwayFromZero),
                data.Budgets.TryGetValue(total.Key, out var budget) ? budget : null)).ToList();
    }

    public static decimal ParseAmount(string text)
    {
        var normalized = text.Trim().Replace(" ", "").Replace("\u00a0", "").Replace("\u202f", "").Replace(',', '.');
        if (!decimal.TryParse(normalized, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint,
            CultureInfo.InvariantCulture, out var amount))
        {
            throw new FormatException("Nieprawidłowa kwota; użyj np. -12,50.");
        }

        return amount;
    }

    public static bool IsCurrency(string? currency) => currency is { Length: 3 } &&
        currency.All(character => character is >= 'A' and <= 'Z' or >= 'a' and <= 'z');
}
