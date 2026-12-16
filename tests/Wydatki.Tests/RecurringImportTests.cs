using System.Text;

namespace Wydatki.Tests;

public sealed class RecurringImportTests
{
    [Fact]
    public void ShorteningAndExtendingCycleChangesPresentationWithoutErasingPersistentCoverage()
    {
        using var directory = new TestDirectory();
        var data = new ExpenseData();
        var recurring = new RecurringExpenseService(data);
        var expense = recurring.Add("Netflix", 50m, "PLN", "Rozrywka", Recurrence.Monthly, new(2026, 12, 31));
        new ExpenseService(data).AddRule("Netflix", "Bank");
        Import(data, "2027-01-20;-50;PLN;Netflix");
        recurring.End(expense.Id, new(2027, 1, 30));
        var service = new ExpenseService(data);
        var bank = Assert.Single(data.Transactions);
        Assert.Equal(expense.Id, bank.RecurringExpenseId);
        Assert.Equal("Bank", service.CategoryFor(bank));
        var presented = Assert.Single(service.Transactions(2027, 1));
        Assert.Null(presented.RecurringExpenseId);
        Assert.Null(presented.RecurringCategory);
        Assert.Equal(50m, Assert.Single(service.Report(2027, 1), total => total.Category == "Bank").Amount);
        var path = directory.FilePath("data.json");
        new JsonStore().Save(path, data);
        var loaded = new JsonStore().Load(path);
        Assert.Equal(bank, Assert.Single(loaded.Transactions));
        new RecurringExpenseService(loaded).End(expense.Id, new(2027, 1, 31));
        var restored = Assert.Single(new ExpenseService(loaded).Transactions(2027, 1));
        Assert.Equal(expense.Id, restored.RecurringExpenseId);
        Assert.Equal("Rozrywka", new ExpenseService(loaded).CategoryFor(restored));
        Assert.Empty(new RecurringExpenseService(loaded).PendingOccurrences(2027, 1));
        Assert.Equal(50m, new ExpenseService(loaded).Report(2027, 1).Sum(total => total.Amount));
    }

    [Fact]
    public void LargeInterleavedMonthBatchMatchesEachCycleOnceInInsertionOrder()
    {
        var data = new ExpenseData();
        var recurring = new RecurringExpenseService(data);
        var ids = Enumerable.Range(0, 100).Select(index => recurring.Add("Rachunek", 10m, "PLN", "Dom",
            Recurrence.Monthly, new(2026, 12, index % 28 + 1)).Id).ToList();
        var rows = Enumerable.Range(0, 6000).Select(index => new Transaction(
            new(2026 + index % 2, index % 2 == 0 ? 12 : 1, 1), -10m, "PLN", "Rachunek"));
        var matched = recurring.MatchImports(rows);
        Assert.Equal(6000, matched.Count);
        Assert.Equal(200, matched.Count(transaction => transaction.RecurringExpenseId.HasValue));
        Assert.Equal(ids, matched.Where(transaction => transaction.Date.Year == 2026 && transaction.RecurringExpenseId.HasValue)
            .Select(transaction => transaction.RecurringExpenseId!.Value));
        Assert.Equal(ids, matched.Where(transaction => transaction.Date.Year == 2027 && transaction.RecurringExpenseId.HasValue)
            .Select(transaction => transaction.RecurringExpenseId!.Value));
        Assert.Empty(data.Transactions);
    }

    private static ImportResult Import(ExpenseData data, string rows) => new CsvImporter().Import(
        Encoding.UTF8.GetBytes("data;kwota;waluta;opis\n" + rows), data);

    [Fact]
    public void MatchingImportReplacesVirtualOccurrenceAndPreservesExactMoneyAndBankDate()
    {
        using var directory = new TestDirectory();
        var data = new ExpenseData();
        var recurring = new RecurringExpenseService(data);
        var expense = recurring.Add("Netflix", 49.99m, "PLN", "Rozrywka", Recurrence.Monthly, new(2026, 12, 31));
        var service = new ExpenseService(data);
        service.AddRule("Netflix", "Inna");
        service.SetBudget("Rozrywka", 50m);
        Assert.Equal(1, Import(data, "2026-12-20;-49,99;pln;netflix\n").ImportedCount);
        var bank = Assert.Single(data.Transactions);
        Assert.Equal(expense.Id, bank.RecurringExpenseId);
        Assert.Equal("Rozrywka", bank.RecurringCategory);
        Assert.Equal(new DateOnly(2026, 12, 20), bank.Date);
        Assert.Null(bank.Payer);
        Assert.Null(bank.Shares);
        Assert.Equal(bank, Assert.Single(service.Transactions(2026, 12, "Rozrywka")));
        Assert.Empty(recurring.PendingOccurrences(2026, 12));
        var total = Assert.Single(service.Report(2026, 12), total => total.Category == "Rozrywka");
        Assert.Equal(49.99m, total.Amount);
        Assert.False(total.IsOverBudget);
        Assert.Equal(49.99m, service.Report(2026, 12).Sum(total => total.Amount));
        Assert.Equal(49.99m, recurring.Forecast(new(2026, 11, 1)).Sum(total => total.Amount));
        Assert.Equal(49.99m, recurring.Forecast(new(2026, 12, 1)).Sum(total => total.Amount));
        Assert.True(Import(data, "2026-12-20;-49,99;pln;netflix\n").AlreadyImported);
        var path = directory.FilePath("data.json");
        new JsonStore().Save(path, data);
        var loaded = new JsonStore().Load(path);
        Assert.Equal(bank, Assert.Single(loaded.Transactions));
        Assert.Equal(49.99m, new ExpenseService(loaded).Report(2026, 12).Sum(total => total.Amount));
        service.RemoveCategory("Rozrywka");
        Assert.Equal(ExpenseData.Uncategorized, Assert.Single(data.Transactions).RecurringCategory);
        Assert.Equal(49.99m, Assert.Single(service.Report(2026, 12)).Amount);
    }

    [Theory]
    [InlineData("2026-12-10;-50;EUR;Netflix")]
    [InlineData("2026-12-10;-50,001;PLN;Netflix")]
    [InlineData("2026-12-10;-49,999;PLN;Netflix")]
    [InlineData("2026-12-10;50;PLN;Netflix")]
    [InlineData("2026-12-10;0;PLN;Netflix")]
    [InlineData("2026-12-10;-50;PLN;Netflix zakup")]
    [InlineData("2026-11-10;-50;PLN;Netflix")]
    public void DifferentAmountCurrencyDescriptionOrInactiveMonthDoesNotMatch(string row)
    {
        var data = new ExpenseData();
        new RecurringExpenseService(data).Add("Netflix", 50m, "PLN", "Rozrywka", Recurrence.Monthly, new(2026, 12, 1));
        Import(data, row);
        Assert.Null(Assert.Single(data.Transactions).RecurringExpenseId);
        Assert.Single(new RecurringExpenseService(data).PendingOccurrences(2026, 12));
    }

    [Fact]
    public void EachCycleMonthMatchesOnlyOnceAcrossRowsAndFilesWithoutDiscardingExtraPurchases()
    {
        var data = new ExpenseData();
        var recurring = new RecurringExpenseService(data);
        var expense = recurring.Add("Netflix", 50m, "PLN", "Rozrywka", Recurrence.Monthly, new(2026, 12, 1));
        Import(data, "2026-12-02;-50;PLN;Netflix\n2026-12-03;-50;PLN;Netflix\n");
        Import(data, "2026-12-04;-50;PLN;Netflix\n2027-01-02;-50;PLN; Netflix \n");
        Assert.Equal(4, data.Transactions.Count);
        Assert.Equal(2, data.Transactions.Count(transaction => transaction.RecurringExpenseId == expense.Id));
        Assert.Null(data.Transactions[1].RecurringExpenseId);
        Assert.Null(data.Transactions[2].RecurringExpenseId);
        Assert.Equal(150m, new ExpenseService(data).Report(2026, 12).Sum(total => total.Amount));
        Assert.Equal(50m, new ExpenseService(data).Report(2027, 1).Sum(total => total.Amount));
        Assert.Empty(recurring.PendingOccurrences(2027, 1));
    }

    [Fact]
    public void IdenticalCyclesMatchInInsertionOrderOnePaymentPerCycle()
    {
        var data = new ExpenseData();
        var recurring = new RecurringExpenseService(data);
        var first = recurring.Add("Rachunek", 10m, "PLN", "Dom", Recurrence.Monthly, new(2026, 12, 20));
        var second = recurring.Add("Rachunek", 10m, "PLN", "Dom", Recurrence.Monthly, new(2026, 12, 1));
        Import(data, "2026-12-01;-10;PLN;Rachunek\n2026-12-02;-10;PLN;Rachunek");
        Assert.Equal(first.Id, data.Transactions[0].RecurringExpenseId);
        Assert.Equal(second.Id, data.Transactions[1].RecurringExpenseId);
        Assert.Empty(recurring.PendingOccurrences(2026, 12));
        Assert.Equal(20m, new ExpenseService(data).Report(2026, 12).Sum(total => total.Amount));
    }

    [Fact]
    public void YearlyAndEndedCyclesOnlyMatchMonthsWithAnOccurrence()
    {
        var data = new ExpenseData();
        var recurring = new RecurringExpenseService(data);
        var yearly = recurring.Add("Polisa", 600m, "PLN", "Dom", Recurrence.Yearly, new(2026, 12, 20));
        recurring.End(yearly.Id, new(2027, 12, 20));
        Import(data, "2027-01-01;-600;PLN;Polisa\n2027-12-01;-600;PLN;Polisa\n2028-12-01;-600;PLN;Polisa");
        Assert.Null(data.Transactions[0].RecurringExpenseId);
        Assert.Equal(yearly.Id, data.Transactions[1].RecurringExpenseId);
        Assert.Null(data.Transactions[2].RecurringExpenseId);
        Assert.Equal(600m, new ExpenseService(data).Report(2027, 12).Sum(total => total.Amount));
    }

    [Fact]
    public async Task AsyncImportSharesMatchingAndKeepsValidRowsDespiteBadInput()
    {
        using var directory = new TestDirectory();
        var data = new ExpenseData();
        new RecurringExpenseService(data).Add("Netflix", 50m, "PLN", "Rozrywka", Recurrence.Monthly, new(2026, 12, 1));
        var path = directory.Write("bank.csv", "data;kwota;waluta;opis\ninvalid\n2026-12-02;-50;PLN;Netflix");
        var result = await new CsvImporter().ImportAsync(path, data);
        Assert.Equal(1, result.ImportedCount);
        Assert.Equal(2, Assert.Single(result.Errors).LineNumber);
        Assert.NotNull(Assert.Single(data.Transactions).RecurringExpenseId);
        Assert.Equal(50m, new ExpenseService(data).Report(2026, 12).Sum(total => total.Amount));
    }
}
