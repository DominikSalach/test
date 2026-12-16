namespace Wydatki.Tests;

public sealed class CliTests
{
    [Fact]
    public void ReportWithTinyBudgetShowsActualPercentageWithoutOverflow()
    {
        using var directory = new TestDirectory();
        var path = directory.FilePath("data.json");
        var data = new ExpenseData();
        new ExpenseService(data).SetBudget(ExpenseData.Uncategorized, 0.0000000000000000000000000001m);
        data.Transactions.Add(new(new DateOnly(2026, 12, 1), -1m, "PLN", "Zakup"));
        new JsonStore().Save(path, data);
        using var output = new StringWriter();
        using var error = new StringWriter();

        Assert.Equal(0, Cli.Run(["--data", path, "report", "2026-12"], output, error));

        Assert.Contains("(1000000000000000000000000000000%)", output.ToString());
        Assert.Contains("UWAGA: przekroczono budżet", output.ToString());
        Assert.Contains("Razem: 1,00 PLN", output.ToString());
        Assert.Equal("", error.ToString());
    }

    [Fact]
    public void ReportShowsPercentOnlyForBudgetedCategoriesIncludingZeroAndUnspentBudgets()
    {
        using var directory = new TestDirectory();
        var path = directory.FilePath("data.json");
        var data = new ExpenseData();
        var service = new ExpenseService(data);
        service.AddRule("Sklep", "Jedzenie");
        service.SetBudget("Jedzenie", 100m);
        service.SetBudget("Transport", 50m);
        service.SetBudget("Zerowy", 0m);
        data.Transactions.AddRange([
            new(new DateOnly(2026, 12, 1), -124m, "PLN", "Sklep"),
            new(new DateOnly(2026, 12, 2), -10m, "PLN", "Inne")
        ]);
        new JsonStore().Save(path, data);
        using var output = new StringWriter();
        using var error = new StringWriter();

        Assert.Equal(0, Cli.Run(["--data", path, "report", "2026-12"], output, error));

        Assert.Contains("Jedzenie: 124,00 PLN / budżet 100,00 PLN (124%)", output.ToString());
        Assert.Contains("Transport: 0,00 PLN / budżet 50,00 PLN (0%)", output.ToString());
        Assert.Contains("Zerowy: 0,00 PLN / budżet 0,00 PLN (— (budżet 0 PLN))", output.ToString());
        Assert.Contains($"Bez kategorii: 10,00 PLN{Environment.NewLine}", output.ToString());
        Assert.Equal("", error.ToString());
    }

    [Fact]
    public void CompleteWorkflowPersistsImportsShowsBudgetWarningAndExportsJson()
    {
        using var directory = new TestDirectory();
        var dataPath = directory.FilePath("data.json");
        var csvPath = directory.Write("bank.csv", "data;kwota;waluta;opis\n2026-12-15;-12,50;PLN;Biedronka\nzły wiersz");
        using var output = new StringWriter();
        using var error = new StringWriter();
        int Run(params string[] command) => Cli.Run(["--data", dataPath, .. command], output, error);

        Assert.Equal(0, Run("category", "Jedzenie"));
        Assert.Equal(0, Run("rule", "biedronka", "Jedzenie"));
        Assert.Equal(0, Run("budget", "Jedzenie", "10,00"));
        Assert.Equal(0, Run("rate", "EUR", "4,40"));
        Assert.Equal(0, Run("import", csvPath));
        Assert.Contains("Wiersz 3:", error.ToString());
        Assert.Equal(0, Run("import", csvPath));
        Assert.Equal(0, Run("report", "2026-12"));
        Assert.Contains("Pominięto", output.ToString());
        Assert.Contains("Jedzenie: 12,50 PLN / budżet 10,00 PLN", output.ToString());
        Assert.Contains("UWAGA: przekroczono budżet", output.ToString());
        Assert.Contains("Razem: 12,50 PLN", output.ToString());
        var exportPath = directory.FilePath("export.json");
        Assert.Equal(0, Run("export", exportPath));
        var exported = new JsonStore().Load(exportPath);
        Assert.Single(exported.Transactions);
        Assert.Single(exported.ImportedFiles);
        Assert.Equal(4.40m, exported.ExchangeRates["EUR"]);
        Assert.Equal(File.ReadAllText(dataPath), File.ReadAllText(exportPath));
    }

    [Theory]
    [InlineData("unknown")]
    [InlineData("import")]
    [InlineData("budget", "Jedzenie", "-1")]
    [InlineData("rate", "PLN", "2")]
    [InlineData("report", "2026-13")]
    [InlineData("report", "2026-1")]
    [InlineData("import", "missing.csv")]
    public void InvalidCommandReturnsErrorAndDoesNotCreateDataFile(params string[] command)
    {
        using var directory = new TestDirectory();
        var path = directory.FilePath("data.json");
        using var output = new StringWriter();
        using var error = new StringWriter();

        var exitCode = Cli.Run(["--data", path, .. command], output, error);

        Assert.Equal(1, exitCode);
        Assert.Contains("Błąd:", error.ToString());
        Assert.False(File.Exists(path));
    }

    [Fact]
    public void CorruptedDataIsReportedWithoutOverwritingIt()
    {
        using var directory = new TestDirectory();
        var path = directory.Write("data.json", "{broken");
        using var output = new StringWriter();
        using var error = new StringWriter();

        Assert.Equal(1, Cli.Run(["--data", path, "category", "Jedzenie"], output, error));
        Assert.Contains("Błąd:", error.ToString());
        Assert.Equal("{broken", File.ReadAllText(path));
    }

    [Fact]
    public void NoArgumentsShowsHelp()
    {
        using var output = new StringWriter();
        using var error = new StringWriter();

        Assert.Equal(0, Cli.Run([], output, error));
        Assert.Contains("Użycie:", output.ToString());
        Assert.Empty(error.ToString());
    }
}
