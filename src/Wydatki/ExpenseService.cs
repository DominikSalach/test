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

    public IReadOnlyList<CategoryTotal> Report(int year, int month)
    {
        _ = new DateOnly(year, month, 1);
        var totals = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);
        foreach (var transaction in data.Transactions.Where(transaction =>
            transaction.Date.Year == year && transaction.Date.Month == month && transaction.Amount < 0))
        {
            if (!data.ExchangeRates.TryGetValue(transaction.Currency, out var rate))
            {
                throw new InvalidDataException($"Brak kursu waluty {transaction.Currency}. Ustaw go poleceniem rate.");
            }

            var category = data.Rules.FirstOrDefault(rule =>
                transaction.Description.Contains(rule.Contains, StringComparison.OrdinalIgnoreCase))?.Category
                ?? ExpenseData.Uncategorized;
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
        var normalized = text.Trim().Replace(" ", "").Replace("\u00a0", "").Replace("\u202f", "");
        var commaIndex = normalized.IndexOf(',');
        if (commaIndex >= 0 && normalized.Contains('.'))
        {
            var groups = normalized[..commaIndex].TrimStart('+', '-').Split('.');
            if (groups.Length < 2 || groups[0].Length is < 1 or > 3 ||
                groups.Skip(1).Any(group => group.Length != 3) ||
                groups.Any(group => group.Any(character => character is < '0' or > '9')) ||
                normalized[(commaIndex + 1)..].Contains('.'))
            {
                throw new FormatException("Nieprawidłowa kwota; użyj np. -1.234,56.");
            }

            normalized = normalized.Replace(".", "");
        }

        normalized = normalized.Replace(',', '.');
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
