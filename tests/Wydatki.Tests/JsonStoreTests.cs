using System.Text.Json;

namespace Wydatki.Tests;

public sealed class JsonStoreTests
{
    [Fact]
    public void SavesAndReloadsAllDataIncludingPolishTextAndCaseInsensitiveConfiguration()
    {
        using var directory = new TestDirectory();
        var data = new ExpenseData();
        data.Transactions.Add(new(new DateOnly(2026, 12, 1), -12.50m, "PLN", "Żółć i pieczywo"));
        data.ImportedFiles.Add("ABC123");
        var service = new ExpenseService(data);
        service.AddRule("pieczywo", "Żywność");
        service.SetBudget("Żywność", 100m);
        service.SetRate("CHF", 4.75m);
        var store = new JsonStore();
        var path = directory.FilePath("nested/data.json");

        store.Save(path, data);
        var loaded = store.Load(path);

        Assert.Equal(data.Transactions, loaded.Transactions);
        Assert.Equal(data.ImportedFiles, loaded.ImportedFiles);
        Assert.Equal(data.Categories, loaded.Categories);
        Assert.Equal(data.Rules, loaded.Rules);
        Assert.Equal(100m, loaded.Budgets["żywność"]);
        Assert.Equal(4.75m, loaded.ExchangeRates["chf"]);
        Assert.Contains("Żółć", File.ReadAllText(path));
        Assert.Empty(Directory.GetFiles(directory.FilePath("nested"), "*.tmp"));
    }

    [Fact]
    public void ReplacesExistingFileWithCompleteNewState()
    {
        using var directory = new TestDirectory();
        var path = directory.FilePath("data.json");
        var store = new JsonStore();
        store.Save(path, new ExpenseData());
        var data = store.Load(path);
        new ExpenseService(data).AddCategory("Jedzenie");

        store.Save(path, data);

        Assert.Contains("Jedzenie", store.Load(path).Categories);
    }

    [Fact]
    public void MissingFileCreatesDefaultStateWithoutWritingFile()
    {
        using var directory = new TestDirectory();
        var path = directory.FilePath("missing.json");
        var data = new JsonStore().Load(path);

        Assert.Empty(data.Transactions);
        Assert.Equal(1m, data.ExchangeRates["PLN"]);
        Assert.False(File.Exists(path));
    }

    [Theory]
    [InlineData("null")]
    [InlineData("{\"transactions\":null}")]
    [InlineData("{\"categories\":[]}")]
    [InlineData("{\"transactions\":[null]}")]
    [InlineData("{\"rules\":[null]}")]
    [InlineData("{\"exchangeRates\":{\"PLN\":2}}")]
    [InlineData("{\"exchangeRates\":{\"PLN\":1,\"EUR\":-1}}")]
    [InlineData("{\"budgets\":{\"Nieistniejąca\":10}}")]
    public void RejectsInvalidState(string json)
    {
        using var directory = new TestDirectory();
        var path = directory.Write("data.json", json);

        Assert.Throws<InvalidDataException>(() => new JsonStore().Load(path));
        Assert.Equal(json, File.ReadAllText(path));
    }

    [Fact]
    public void MalformedJsonIsNotOverwritten()
    {
        using var directory = new TestDirectory();
        var path = directory.Write("data.json", "{broken");

        Assert.Throws<JsonException>(() => new JsonStore().Load(path));
        Assert.Equal("{broken", File.ReadAllText(path));
    }
}
