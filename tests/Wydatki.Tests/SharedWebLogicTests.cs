using Wydatki.Web;

namespace Wydatki.Tests;

public sealed class SharedWebLogicTests
{
    [Fact]
    public void ConsoleAndWebReferenceSameCoreAssembly()
    {
        Assert.Equal("Wydatki.Core", typeof(ExpenseService).Assembly.GetName().Name);
        Assert.Equal(typeof(ExpenseService).Assembly, typeof(CsvImporter).Assembly);
        Assert.Equal(typeof(ExpenseService).Assembly, typeof(JsonStore).Assembly);
        Assert.Equal(typeof(ExpenseService).Assembly, typeof(ExpenseData).Assembly);
        Assert.Contains(typeof(Cli).Assembly.GetReferencedAssemblies(), assembly => assembly.Name == "Wydatki.Core");
        Assert.Contains(typeof(ExpensesController).Assembly.GetReferencedAssemblies(), assembly => assembly.Name == "Wydatki.Core");
    }

    [Fact]
    public void RemovingCategoryRemovesItsRulesAndBudgetButPreservesTransactions()
    {
        var data = new ExpenseData();
        var service = new ExpenseService(data);
        service.AddRule("sklep", "Jedzenie");
        service.SetBudget("Jedzenie", 10);
        data.Transactions.Add(new(new DateOnly(2026, 12, 1), -12.50m, "PLN", "Sklep"));

        service.RemoveCategory("jedzenie");

        Assert.Single(data.Categories);
        Assert.Empty(data.Rules);
        Assert.Empty(data.Budgets);
        Assert.Single(data.Transactions);
        Assert.Equal(ExpenseData.Uncategorized, service.CategoryFor(data.Transactions[0]));
        Assert.Equal(12.50m, Assert.Single(service.Report(2026, 12)).Amount);
    }

    [Fact]
    public void RemovingUncategorizedCategoryThrowsInvalidOperationWithoutMutation()
    {
        var data = new ExpenseData();
        var service = new ExpenseService(data);
        service.AddRule("sklep", ExpenseData.Uncategorized);
        service.SetBudget(ExpenseData.Uncategorized, 10);

        var exception = Assert.Throws<InvalidOperationException>(() => service.RemoveCategory("BEZ KATEGORII"));

        Assert.Contains("Nie można usunąć kategorii Bez kategorii", exception.Message);
        Assert.Equal(ExpenseData.Uncategorized, Assert.Single(data.Categories));
        Assert.Equal(ExpenseData.Uncategorized, Assert.Single(data.Rules).Category);
        Assert.Equal(10m, Assert.Single(data.Budgets).Value);
    }

    [Fact]
    public void RemovingRuleBudgetAndRatePreservesOtherSettings()
    {
        var data = new ExpenseData();
        var service = new ExpenseService(data);
        service.AddRule("sklep", "Jedzenie");
        service.AddRule("bilet", "Transport");
        service.SetBudget("Jedzenie", 10);
        service.SetBudget("Transport", 20);

        service.RemoveRule(0);
        service.RemoveBudget("jedzenie");
        service.RemoveRate("eur");

        Assert.Equal("Transport", Assert.Single(data.Rules).Category);
        Assert.Equal("Transport", Assert.Single(data.Budgets).Key);
        Assert.False(data.ExchangeRates.ContainsKey("EUR"));
        Assert.Equal(1, data.ExchangeRates["PLN"]);
    }

    [Fact]
    public void TransactionFiltersUseCurrentFirstMatchingRuleIncludeIncomeAndIgnoreCase()
    {
        var data = new ExpenseData();
        data.Transactions.AddRange([
            new(new DateOnly(2026, 12, 1), -10, "PLN", "Sklep"),
            new(new DateOnly(2026, 12, 2), 20, "PLN", "Sklep zwrot"),
            new(new DateOnly(2026, 11, 1), -10, "PLN", "Sklep"),
            new(new DateOnly(2026, 12, 3), -5, "PLN", "Bilet")
        ]);
        var service = new ExpenseService(data);
        service.AddRule("sklep", "Jedzenie");
        service.AddRule("zwrot", "Inne");

        var rows = service.Transactions(2026, 12, "jedzenie");
        Assert.Equal(2, rows.Count);
        Assert.Equal(20, rows[0].Amount);
        Assert.Equal(3, service.Transactions(2026, 12).Count);
        Assert.Equal(ExpenseData.Uncategorized, service.CategoryFor(data.Transactions[3]));
    }

    [Fact]
    public void RepositorySerializesUpdatesAndReloadsExternalChanges()
    {
        using var directory = new TestDirectory();
        var path = directory.FilePath("data.json");
        var repository = new ExpenseRepository(path);
        Parallel.For(0, 20, index => repository.Update(data => new ExpenseService(data).AddCategory("Kategoria " + index)));
        Assert.Equal(21, repository.Read().Categories.Count);
        var data = new JsonStore().Load(path);
        new ExpenseService(data).AddCategory("Z konsoli");
        new JsonStore().Save(path, data);
        Assert.Contains("Z konsoli", repository.Read().Categories);
        Assert.Throws<ArgumentException>(() => repository.Update<bool>(current =>
        {
            current.Categories.Add("Niezapisana");
            throw new ArgumentException("Błąd");
        }));
        Assert.DoesNotContain("Niezapisana", repository.Read().Categories);
    }

    [Fact]
    public void ByteImportUsesSameFingerprintAndDoesNotMutateOnInvalidHeader()
    {
        var data = new ExpenseData();
        var importer = new CsvImporter();
        var bytes = System.Text.Encoding.UTF8.GetBytes("data;kwota;waluta;opis\n2026-12-01;-10;PLN;Sklep");
        Assert.Equal(1, importer.Import(bytes, data).ImportedCount);
        Assert.True(importer.Import(bytes, data).AlreadyImported);
        Assert.Throws<FormatException>(() => importer.Import([65], data));
        Assert.Single(data.Transactions);
        Assert.Single(data.ImportedFiles);
    }
}
