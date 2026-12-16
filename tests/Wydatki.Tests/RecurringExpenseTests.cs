namespace Wydatki.Tests;

public sealed class RecurringExpenseTests
{
    [Theory]
    [InlineData(2027, 2, 28)]
    [InlineData(2028, 2, 29)]
    [InlineData(2027, 3, 31)]
    [InlineData(2027, 4, 30)]
    public void MonthlyUsesOriginalDayClampedToMonthEnd(int year, int month, int day)
    {
        var data = new ExpenseData();
        var service = new RecurringExpenseService(data);
        var expense = service.Add("Czynsz", 100m, "pln", "Dom", Recurrence.Monthly, new(2027, 1, 31));

        var occurrence = Assert.Single(service.Occurrences(year, month));

        Assert.Equal(new DateOnly(year, month, day), occurrence.Date);
        Assert.Equal(-100m, occurrence.Amount);
        Assert.Equal("PLN", occurrence.Currency);
        Assert.Equal(expense.Id, occurrence.RecurringExpenseId);
        Assert.Empty(service.Occurrences(2026, 12));
    }

    [Theory]
    [InlineData(2024, 29)]
    [InlineData(2025, 28)]
    [InlineData(2028, 29)]
    public void YearlyHandlesLeapYearsAndOnlyAnniversaryMonth(int year, int day)
    {
        var service = new RecurringExpenseService(new ExpenseData());
        service.Add("Polisa", 600m, "PLN", "Dom", Recurrence.Yearly, new(2024, 2, 29));
        Assert.Equal(new DateOnly(year, 2, day), Assert.Single(service.Occurrences(year, 2)).Date);
        Assert.Empty(service.Occurrences(year, 3));
        Assert.Empty(service.Occurrences(2023, 2));
    }

    [Fact]
    public void EndIsInclusiveAndPreservesHistoricalOccurrences()
    {
        var service = new RecurringExpenseService(new ExpenseData());
        var expense = service.Add("Netflix", 50m, "PLN", "Rozrywka", Recurrence.Monthly, new(2026, 12, 31));
        Assert.Throws<ArgumentException>(() => service.End(expense.Id, new(2026, 12, 30)));
        Assert.Throws<ArgumentException>(() => service.End(Guid.NewGuid(), new(2027, 1, 1)));
        service.End(expense.Id, new(2027, 1, 31));
        Assert.Single(service.Occurrences(2026, 12));
        Assert.Single(service.Occurrences(2027, 1));
        Assert.Empty(service.Occurrences(2027, 2));
        service.End(expense.Id, new(2027, 1, 30));
        Assert.Empty(service.Occurrences(2027, 1));
    }

    [Fact]
    public void ForecastUsesOnlyNextMonthsCyclesRatesRoundingAndAllBudgets()
    {
        var data = new ExpenseData();
        var recurring = new RecurringExpenseService(data);
        var expenses = new ExpenseService(data);
        expenses.SetBudget("Dom", 8.99m);
        expenses.SetBudget("Rozrywka", 10m);
        expenses.SetBudget("Pusty", 0m);
        recurring.Add("Rachunek", 1.001m, "EUR", "Dom", Recurrence.Monthly, new(2026, 12, 31));
        recurring.Add("Rachunek 2", 1m, "EUR", "Dom", Recurrence.Monthly, new(2026, 12, 1));
        recurring.Add("Netflix", 10m, "PLN", "Rozrywka", Recurrence.Monthly, new(2027, 1, 1));
        recurring.Add("Polisa", 100m, "PLN", "Dom", Recurrence.Yearly, new(2026, 12, 15));
        recurring.Add("Później", 100m, "PLN", "Dom", Recurrence.Monthly, new(2027, 2, 1));
        var ended = recurring.Add("Koniec", 100m, "PLN", "Dom", Recurrence.Monthly, new(2026, 12, 1));
        recurring.End(ended.Id, new(2026, 12, 31));
        data.Transactions.Add(new(new(2027, 1, 1), -1000m, "PLN", "Bank"));

        var forecast = recurring.Forecast(new(2026, 12, 16));

        var home = Assert.Single(forecast, total => total.Category == "Dom");
        Assert.Equal(9m, home.Amount);
        Assert.True(home.IsOverBudget);
        Assert.False(Assert.Single(forecast, total => total.Category == "Rozrywka").IsOverBudget);
        Assert.Equal(0m, Assert.Single(forecast, total => total.Category == "Pusty").Amount);
        Assert.Equal(19m, forecast.Sum(total => total.Amount));
        Assert.Single(data.Transactions);
    }

    [Fact]
    public void ReportAndTransactionsIncludeMarkedCyclesWithoutMutatingOrApplyingRules()
    {
        var data = new ExpenseData();
        var service = new ExpenseService(data);
        service.AddRule("Netflix", "Inna");
        new RecurringExpenseService(data).Add("Netflix", 50m, "PLN", "Rozrywka", Recurrence.Monthly, new(2026, 12, 10));
        data.Transactions.Add(new(new(2026, 12, 1), -5m, "PLN", "Bank"));

        Assert.Equal(55m, service.Report(2026, 12).Sum(total => total.Amount));
        Assert.Equal(55m, service.Report(2026, 12).Sum(total => total.Amount));
        var cycle = Assert.Single(service.Transactions(2026, 12, "Rozrywka"));
        Assert.NotNull(cycle.RecurringExpenseId);
        Assert.Equal("Rozrywka", service.CategoryFor(cycle));
        Assert.Single(data.Transactions);
        service.RemoveCategory("Rozrywka");
        Assert.Single(service.Transactions(2026, 12), transaction => transaction.RecurringExpenseId.HasValue &&
            service.CategoryFor(transaction) == ExpenseData.Uncategorized);
    }

    [Fact]
    public void MissingRateRejectsReportAndForecastInsteadOfPartialTotals()
    {
        var data = new ExpenseData();
        new RecurringExpenseService(data).Add("Rachunek", 10m, "CHF", "Dom", Recurrence.Monthly, new(2026, 12, 1));
        Assert.Contains("CHF", Assert.Throws<InvalidDataException>(() => new ExpenseService(data).Report(2026, 12)).Message);
        Assert.Contains("CHF", Assert.Throws<InvalidDataException>(() => new RecurringExpenseService(data).Forecast(new(2026, 12, 1))).Message);
    }

    [Theory]
    [InlineData("", 10, "PLN", "Dom", Recurrence.Monthly)]
    [InlineData("Test", 0, "PLN", "Dom", Recurrence.Monthly)]
    [InlineData("Test", -10, "PLN", "Dom", Recurrence.Monthly)]
    [InlineData("Test", 10, "XX", "Dom", Recurrence.Monthly)]
    [InlineData("Test", 10, "PLN", "", Recurrence.Monthly)]
    [InlineData("Test", 10, "PLN", "Dom", (Recurrence)99)]
    public void InvalidCycleDoesNotMutateData(string name, int amount, string currency, string category, Recurrence frequency)
    {
        var data = new ExpenseData();
        Assert.ThrowsAny<ArgumentException>(() => new RecurringExpenseService(data).Add(name, amount, currency, category, frequency, new(2026, 12, 1)));
        Assert.Empty(data.RecurringExpenses);
        Assert.Single(data.Categories);
    }

    [Fact]
    public void LegacyJsonLoadsAndCyclesRoundTripWithEndDate()
    {
        using var directory = new TestDirectory();
        var path = directory.Write("legacy.json", """
            {"transactions":[{"date":"2026-12-01","amount":-10,"currency":"PLN","description":"Bank"}]}
            """);
        var store = new JsonStore();
        var data = store.Load(path);
        Assert.Empty(data.RecurringExpenses);
        Assert.Single(data.Transactions);
        var service = new RecurringExpenseService(data);
        var expense = service.Add("Polisa", 500m, "PLN", "Dom", Recurrence.Yearly, new(2026, 12, 1));
        service.End(expense.Id, new(2027, 12, 1));
        store.Save(path, data);
        var loaded = store.Load(path);
        Assert.Equal(expense with { End = new(2027, 12, 1) }, Assert.Single(loaded.RecurringExpenses));
        Assert.Single(loaded.Transactions);
        Assert.Equal(510m, new ExpenseService(loaded).Report(2026, 12).Sum(total => total.Amount));
    }

    [Theory]
    [InlineData("null")]
    [InlineData("[null]")]
    [InlineData("[{\"id\":\"00000000-0000-0000-0000-000000000000\",\"frequency\":0,\"start\":\"2026-12-01\"}]")]
    public void MalformedCyclesAreRejected(string json)
    {
        using var directory = new TestDirectory();
        var path = directory.Write("data.json", "{\"recurringExpenses\":" + json + "}");
        Assert.Throws<InvalidDataException>(() => new JsonStore().Load(path));
    }
}
