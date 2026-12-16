namespace Wydatki.Tests;

public sealed class RecurringCliTests
{
    [Fact]
    public void ShortenedCycleHasNoCliLabelAndExtendingDoesNotDoubleCount()
    {
        using var directory = new TestDirectory();
        var path = directory.FilePath("data.json");
        var data = new ExpenseData();
        var recurring = new RecurringExpenseService(data);
        var expense = recurring.Add("Netflix", 50m, "PLN", "Rozrywka", Recurrence.Monthly, new(2026, 12, 31));
        new CsvImporter().Import(System.Text.Encoding.UTF8.GetBytes("data;kwota;waluta;opis\n2027-01-20;-50;PLN;Netflix"), data);
        recurring.End(expense.Id, new(2027, 1, 30));
        new JsonStore().Save(path, data);
        using var output = new StringWriter();
        using var error = new StringWriter();
        Assert.Equal(0, Cli.Run(["--data", path, "transactions", "2027-01"], output, error));
        Assert.Contains("Netflix", output.ToString());
        Assert.DoesNotContain("Cykliczny", output.ToString());
        Assert.Equal(0, Cli.Run(["--data", path, "recurring-end", expense.Id.ToString(), "2027-01-31"], output, error));
        output.GetStringBuilder().Clear();
        Assert.Equal(0, Cli.Run(["--data", path, "report", "2027-01"], output, error));
        Assert.Contains("Cykliczny", output.ToString());
        Assert.Contains("Razem: 50,00 PLN", output.ToString());
        Assert.Empty(error.ToString());
    }

    [Fact]
    public void ImportedCycleIsMarkedAndCountedOnceAfterExport()
    {
        using var directory = new TestDirectory();
        var path = directory.FilePath("data.json");
        using var output = new StringWriter();
        using var error = new StringWriter();
        int Run(params string[] command) => Cli.Run(["--data", path, .. command], output, error);
        Assert.Equal(0, Run("recurring-add", "Netflix", "50", "PLN", "Rozrywka", "monthly", "2026-12-31"));
        var csv = directory.Write("bank.csv", "data;kwota;waluta;opis\n2026-12-20;-50;PLN;Netflix");
        Assert.Equal(0, Run("import", csv));
        Assert.Equal(0, Run("transactions", "2026-12"));
        Assert.Contains("1: Cykliczny (pokryty importem): 2026-12-20 Netflix", output.ToString());
        Assert.DoesNotContain("Cykliczny: 2026-12-31", output.ToString());
        Assert.Equal(0, Run("report", "2026-12"));
        Assert.Contains("Razem: 50,00 PLN", output.ToString());
        Assert.Equal(0, Run("export", directory.FilePath("export.json")));
        var loaded = new JsonStore().Load(directory.FilePath("export.json"));
        Assert.NotNull(Assert.Single(loaded.Transactions).RecurringExpenseId);
        Assert.Single(new ExpenseService(loaded).Transactions(2026, 12));
        Assert.Equal("", error.ToString());
    }

    [Fact]
    public void AddListReportTransactionsForecastEndAndExportWorkTogether()
    {
        using var directory = new TestDirectory();
        var path = directory.FilePath("data.json");
        using var output = new StringWriter();
        using var error = new StringWriter();
        int Run(params string[] command) => Cli.Run(["--data", path, .. command], output, error);
        Assert.Equal(0, Run("recurring-add", "Netflix", "50", "PLN", "Rozrywka", "monthly", "2026-12-31"));
        Assert.Equal(0, Run("budget", "Rozrywka", "40"));
        var id = new JsonStore().Load(path).RecurringExpenses.Single().Id.ToString();
        Assert.Equal(0, Run("recurring-list"));
        Assert.Contains(id, output.ToString());
        Assert.Equal(0, Run("report", "2026-12"));
        Assert.Equal(0, Run("transactions", "2026-12"));
        Assert.Contains("Cykliczny: 2026-12-31 Netflix", output.ToString());
        Assert.Contains("Razem: 50,00 PLN", output.ToString());
        Assert.Equal(0, Run("forecast", "2026-12"));
        Assert.Contains("za 2027-01", output.ToString());
        Assert.Contains("UWAGA: przekroczono budżet", output.ToString());
        Assert.Equal(0, Run("forecast"));
        Assert.Equal(0, Run("recurring-end", id, "2026-12-31"));
        Assert.Equal(0, Run("recurring-list"));
        Assert.Contains("zakończenie 2026-12-31", output.ToString());
        output.GetStringBuilder().Clear();
        Assert.Equal(0, Run("forecast", "2026-12"));
        Assert.Contains("Razem: 0,00 PLN", output.ToString());
        Assert.Equal(0, Run("export", directory.FilePath("export.json")));
        Assert.Single(new JsonStore().Load(directory.FilePath("export.json")).RecurringExpenses);
        Assert.Empty(new JsonStore().Load(path).Transactions);
        Assert.Equal("", error.ToString());
    }

    [Theory]
    [InlineData("recurring-add", "Test", "0", "PLN", "Dom", "monthly", "2026-12-01")]
    [InlineData("recurring-add", "Test", "10", "PLN", "Dom", "weekly", "2026-12-01")]
    [InlineData("recurring-add", "Test", "10", "PLN", "Dom", "monthly", "2026-02-30")]
    [InlineData("recurring-end", "bad-id", "2026-12-01")]
    [InlineData("forecast", "2026-13")]
    public void InvalidCommandReportsErrorWithoutSaving(params string[] command)
    {
        using var directory = new TestDirectory();
        var path = directory.FilePath("data.json");
        using var output = new StringWriter();
        using var error = new StringWriter();
        Assert.Equal(1, Cli.Run(["--data", path, .. command], output, error));
        Assert.Contains("Błąd:", error.ToString());
        Assert.False(File.Exists(path));
    }
}
