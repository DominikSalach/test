using System.Text.Json;
using System.Text.Json.Nodes;

namespace Wydatki.Tests;

public sealed class RecurringJsonValidationTests
{
    private static ExpenseData LinkedData()
    {
        var data = new ExpenseData();
        var expense = new RecurringExpenseService(data).Add("Netflix", 50m, "PLN", "Rozrywka", Recurrence.Monthly, new(2026, 12, 31));
        data.Transactions.Add(new(new(2026, 12, 20), -50m, "PLN", "Netflix")
        {
            RecurringExpenseId = expense.Id, RecurringCategory = expense.Category
        });
        return data;
    }

    [Theory]
    [InlineData("missing-category")]
    [InlineData("missing-id")]
    [InlineData("unknown-id")]
    [InlineData("wrong-category")]
    [InlineData("income")]
    [InlineData("zero")]
    [InlineData("duplicate")]
    public void InvalidLinksAreRejectedOnLoadAndSaveWithoutOverwriting(string invalid)
    {
        using var directory = new TestDirectory();
        var path = directory.FilePath("data.json");
        var store = new JsonStore();
        var data = LinkedData();
        store.Save(path, data);
        var original = File.ReadAllText(path);
        var transaction = data.Transactions[0];
        switch (invalid)
        {
            case "missing-category": transaction = transaction with { RecurringCategory = null }; break;
            case "missing-id": transaction = transaction with { RecurringExpenseId = null }; break;
            case "unknown-id": transaction = transaction with { RecurringExpenseId = Guid.NewGuid() }; break;
            case "wrong-category": transaction = transaction with { RecurringCategory = ExpenseData.Uncategorized }; break;
            case "income": transaction = transaction with { Amount = 50m }; break;
            case "zero": transaction = transaction with { Amount = 0m }; break;
            case "duplicate": data.Transactions.Add(transaction with { Date = new(2026, 12, 21) }); break;
        }
        data.Transactions[0] = transaction;
        Assert.Contains("powiązania", Assert.Throws<InvalidDataException>(() => store.Save(path, data)).Message);
        Assert.Equal(original, File.ReadAllText(path));
        File.WriteAllText(path, JsonSerializer.Serialize(data, new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase }));
        Assert.Contains("powiązania", Assert.Throws<InvalidDataException>(() => store.Load(path)).Message);
    }

    [Theory]
    [InlineData("start")]
    [InlineData("frequency")]
    public void MissingRequiredCycleFieldIsRejectedButLegacyCollectionRemainsOptional(string field)
    {
        using var directory = new TestDirectory();
        var path = directory.FilePath("data.json");
        var store = new JsonStore();
        store.Save(path, LinkedData());
        var json = JsonNode.Parse(File.ReadAllText(path))!;
        json["recurringExpenses"]![0]!.AsObject().Remove(field);
        File.WriteAllText(path, json.ToJsonString());
        Assert.Contains(field, Assert.Throws<JsonException>(() => store.Load(path)).Message);
        File.WriteAllText(path, "{\"transactions\":[]}");
        Assert.Empty(store.Load(path).RecurringExpenses);
    }

    [Fact]
    public void LinksInDifferentMonthsAndInactiveMonthsRemainValid()
    {
        using var directory = new TestDirectory();
        var data = LinkedData();
        data.Transactions.Add(data.Transactions[0] with { Date = new(2027, 1, 20), RecurringCategory = "rozrywka" });
        new RecurringExpenseService(data).End(data.RecurringExpenses[0].Id, new(2026, 12, 31));
        var path = directory.FilePath("data.json");
        new JsonStore().Save(path, data);
        var loaded = new JsonStore().Load(path);
        Assert.Equal(2, loaded.Transactions.Count);
        Assert.All(loaded.Transactions, transaction => Assert.NotNull(transaction.RecurringExpenseId));
        Assert.Null(Assert.Single(new ExpenseService(loaded).Transactions(2027, 1)).RecurringExpenseId);
    }
}
