using System.Globalization;

namespace Wydatki;

public sealed class RecurringExpenseService(ExpenseData data)
{
    public RecurringExpense Add(string name, decimal amount, string currency, string category,
        Recurrence frequency, DateOnly start)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentException.ThrowIfNullOrWhiteSpace(category);
        ArgumentException.ThrowIfNullOrWhiteSpace(currency);
        currency = currency.Trim().ToUpperInvariant();
        if (amount <= 0 || !ExpenseService.IsCurrency(currency) || !Enum.IsDefined(frequency))
            throw new ArgumentException("Kwota wydatku musi być dodatnia, waluta trzyliterowa, a cykl miesięczny lub roczny.");
        var expense = new RecurringExpense(Guid.NewGuid(), name.Trim(), amount, currency,
            new ExpenseService(data).AddCategory(category), frequency, start);
        data.RecurringExpenses.Add(expense);
        return expense;
    }

    public void End(Guid id, DateOnly end)
    {
        var index = data.RecurringExpenses.FindIndex(expense => expense.Id == id);
        if (index < 0) throw new ArgumentException("Wydatek cykliczny nie istnieje.");
        var expense = data.RecurringExpenses[index];
        if (end < expense.Start) throw new ArgumentException("Data zakończenia nie może być wcześniejsza niż początek.");
        data.RecurringExpenses[index] = expense with { End = end };
    }

    public IReadOnlyList<Transaction> Occurrences(int year, int month)
        => OccurrencesInInsertionOrder(year, month).OrderBy(transaction => transaction.Date).ToList();

    private List<Transaction> OccurrencesInInsertionOrder(int year, int month)
    {
        var first = new DateOnly(year, month, 1);
        var result = new List<Transaction>();
        foreach (var expense in data.RecurringExpenses)
        {
            if (first < new DateOnly(expense.Start.Year, expense.Start.Month, 1) ||
                (expense.Frequency == Recurrence.Yearly && month != expense.Start.Month)) continue;
            var date = new DateOnly(year, month, Math.Min(expense.Start.Day, DateTime.DaysInMonth(year, month)));
            if (date < expense.Start || (expense.End.HasValue && date > expense.End.Value)) continue;
            result.Add(new Transaction(date, -expense.Amount, expense.Currency, expense.Name)
            {
                RecurringExpenseId = expense.Id,
                RecurringCategory = expense.Category
            });
        }
        return result;
    }

    public IReadOnlyList<CategoryTotal> Forecast(DateOnly currentMonth)
    {
        var next = new DateOnly(currentMonth.Year, currentMonth.Month, 1).AddMonths(1);
        return new ExpenseService(data).TotalsFor(Occurrences(next.Year, next.Month));
    }

    public IReadOnlyList<Transaction> PendingOccurrences(int year, int month)
    {
        var covered = data.Transactions.Where(transaction => transaction.Date.Year == year &&
                transaction.Date.Month == month && transaction.RecurringExpenseId.HasValue)
            .Select(transaction => transaction.RecurringExpenseId!.Value).ToHashSet();
        return Occurrences(year, month).Where(transaction => !covered.Contains(transaction.RecurringExpenseId!.Value)).ToList();
    }

    public IReadOnlyList<Transaction> MatchImports(IEnumerable<Transaction> transactions)
    {
        var covered = data.Transactions.Where(transaction => transaction.RecurringExpenseId.HasValue)
            .Select(transaction => (transaction.RecurringExpenseId!.Value, transaction.Date.Year, transaction.Date.Month)).ToHashSet();
        var result = new List<Transaction>();
        var pendingByMonth = new Dictionary<(int Year, int Month), List<Transaction>>();
        foreach (var transaction in transactions)
        {
            if (transaction.Amount >= 0)
            {
                result.Add(transaction);
                continue;
            }
            var month = (transaction.Date.Year, transaction.Date.Month);
            if (!pendingByMonth.TryGetValue(month, out var pending))
            {
                pending = OccurrencesInInsertionOrder(month.Year, month.Month)
                    .Where(candidate => !covered.Contains((candidate.RecurringExpenseId!.Value, month.Year, month.Month))).ToList();
                pendingByMonth.Add(month, pending);
            }
            var occurrence = pending.FirstOrDefault(candidate => candidate.Amount == transaction.Amount &&
                    candidate.Currency.Equals(transaction.Currency, StringComparison.OrdinalIgnoreCase) &&
                    candidate.Description.Equals(transaction.Description.Trim(), StringComparison.OrdinalIgnoreCase));
            if (occurrence is not null)
            {
                pending.Remove(occurrence);
                result.Add(transaction with { RecurringExpenseId = occurrence.RecurringExpenseId, RecurringCategory = occurrence.RecurringCategory });
            }
            else result.Add(transaction);
        }
        return result;
    }

    public bool IsActive(Transaction transaction) => transaction.RecurringExpenseId.HasValue &&
        OccurrencesInInsertionOrder(transaction.Date.Year, transaction.Date.Month)
            .Any(occurrence => occurrence.RecurringExpenseId == transaction.RecurringExpenseId);

    public Transaction ForPresentation(Transaction transaction) =>
        transaction.RecurringExpenseId.HasValue && !IsActive(transaction)
            ? transaction with { RecurringExpenseId = null, RecurringCategory = null } : transaction;

    public static Recurrence ParseFrequency(string text) => text switch
    {
        "monthly" => Recurrence.Monthly,
        "yearly" => Recurrence.Yearly,
        _ => throw new ArgumentException("Cykl musi mieć wartość monthly (co miesiąc) lub yearly (co rok).")
    };

    public static DateOnly ParseDate(string text) => DateOnly.TryParseExact(text, "yyyy-MM-dd",
        CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) ? date
        : throw new FormatException("Data musi mieć format yyyy-MM-dd.");
}
