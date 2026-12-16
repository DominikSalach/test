using System.Text;

namespace Wydatki.Tests;

public sealed class RefundTests
{
    [Theory]
    [InlineData(129.99, "ALLEGRO ZWROT", true)]
    [InlineData(10, "zwrot", true)]
    [InlineData(10, "Allegro (ZwRoT).", true)]
    [InlineData(10, "BEZZWROTNY", false)]
    [InlineData(10, "zwrotu", true)]
    [InlineData(10, "zwroty", true)]
    [InlineData(10, "ALLEGRO (ZwRoTu).", true)]
    [InlineData(10, "ALLEGRO: ZWROTY!", true)]
    [InlineData(10, "bezzwrotu", false)]
    [InlineData(10, "przedzwroty", false)]
    [InlineData(10, "zwrotuj", false)]
    [InlineData(10, "zwroty123", false)]
    [InlineData(10, "Pensja", false)]
    [InlineData(10, "Przelew od znajomego", false)]
    [InlineData(0, "ZWROT", false)]
    [InlineData(-10, "ZWROT", false)]
    [InlineData(0, "zwrotu", false)]
    [InlineData(-10, "zwroty", false)]
    public void DetectsOnlyPositiveTransactionsWithWholeRefundWord(decimal amount, string description, bool expected)
    {
        var transaction = new Transaction(new(2026, 12, 1), amount, "PLN", description);
        Assert.Equal(expected, transaction.IsRefund);
        Assert.Equal(amount < 0 || expected, transaction.IsExpense);
    }

    [Theory]
    [InlineData("ALLEGRO zwrotu")]
    [InlineData("ALLEGRO zwroty")]
    public void ManualOverridesTakePrecedenceOverRefundWordVariants(string description)
    {
        var transaction = new Transaction(new(2026, 12, 1), 10m, "PLN", description);
        Assert.True(transaction.IsRefund);
        Assert.False((transaction with { RefundOverride = false }).IsRefund);
        Assert.True((transaction with { RefundOverride = true }).IsRefund);
        Assert.False((transaction with { Amount = 0, RefundOverride = true }).IsRefund);
        Assert.False((transaction with { Amount = -10m, RefundOverride = true }).IsRefund);
    }

    [Fact]
    public void ReportSubtractsRefundsUsingCurrentRulesRatesAndBudgets()
    {
        var data = new ExpenseData();
        var service = new ExpenseService(data);
        service.AddRule("Allegro", "Zakupy");
        service.AddRule("ZWROT", "Inna");
        service.SetBudget("Zakupy", 100m);
        data.Transactions.AddRange([
            new(new(2026, 12, 1), -129.99m, "PLN", "ALLEGRO"),
            new(new(2026, 12, 2), 10m, "EUR", "ALLEGRO ZWROT"),
            new(new(2026, 12, 3), 1000m, "PLN", "Pensja"),
            new(new(2026, 12, 4), 20m, "PLN", "Przelew od znajomego"),
            new(new(2026, 11, 1), 10m, "PLN", "ALLEGRO ZWROT")
        ]);
        var total = Assert.Single(service.Report(2026, 12));
        Assert.Equal("Zakupy", total.Category);
        Assert.Equal(84.99m, total.Amount);
        Assert.False(total.IsOverBudget);
        var usage = new BudgetUsageAdapter(total);
        Assert.Equal("85%", usage.Label);
        Assert.Equal(84.99m, usage.BarWidth);
        Assert.Equal("yellow", usage.Color);
        service.RemoveRule(0);
        Assert.Equal(-45m, Assert.Single(service.Report(2026, 12), row => row.Category == "Inna").Amount);
    }

    [Fact]
    public void RefundOnlyMonthHasNegativeUncategorizedTotalAndZeroWidthBar()
    {
        var data = new ExpenseData();
        var service = new ExpenseService(data);
        service.SetBudget(ExpenseData.Uncategorized, 100m);
        data.Transactions.Add(new(new(2026, 12, 2), 129.99m, "PLN", "ZWROT"));
        var total = Assert.Single(service.Report(2026, 12));
        Assert.Equal(-129.99m, total.Amount);
        var usage = new BudgetUsageAdapter(total);
        Assert.Equal("-130%", usage.Label);
        Assert.Equal(0m, usage.BarWidth);
        Assert.Equal("green", usage.Color);
        Assert.DoesNotContain(service.Report(2026, 11), row => row.Amount != 0);
    }

    [Theory]
    [InlineData("ZWROT")]
    [InlineData("zwrotu")]
    [InlineData("ZWROTY")]
    public void LegacyJsonAndExplicitOverridesRoundTripWithoutPersistingComputedFlags(string description)
    {
        using var directory = new TestDirectory();
        var path = directory.Write("legacy.json", $$"""
            {"transactions":[
              {"date":"2026-12-01","amount":10,"currency":"PLN","description":"{{description}}"},
              {"date":"2026-12-02","amount":20,"currency":"PLN","description":"Korekta zakupu"},
              {"date":"2026-12-03","amount":30,"currency":"PLN","description":"{{description}}"}
            ]}
            """);
        var store = new JsonStore();
        var data = store.Load(path);
        Assert.True(data.Transactions[0].IsRefund);
        var service = new ExpenseService(data);
        service.SetRefund(2, true);
        service.SetRefund(3, false);
        store.Save(path, data);
        data = store.Load(path);
        Assert.Null(data.Transactions[0].RefundOverride);
        Assert.True(data.Transactions[0].IsRefund);
        Assert.True(data.Transactions[1].IsRefund);
        Assert.False(data.Transactions[2].IsRefund);
        Assert.Equal(-30m, Assert.Single(new ExpenseService(data).Report(2026, 12)).Amount);
        var json = File.ReadAllText(path);
        Assert.Contains("\"refundOverride\": false", json);
        Assert.DoesNotContain("\"isRefund\"", json);
        Assert.DoesNotContain("\"isExpense\"", json);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(3)]
    [InlineData(1)]
    [InlineData(2)]
    public void InvalidRefundSelectionDoesNotMutateData(int number)
    {
        var data = new ExpenseData();
        data.Transactions.AddRange([
            new(new(2026, 12, 1), -10m, "PLN", "Zakup"),
            new(new(2026, 12, 1), 0m, "PLN", "Zero")
        ]);
        var before = data.Transactions.ToArray();
        Assert.Throws<ArgumentException>(() => new ExpenseService(data).SetRefund(number, true));
        Assert.Equal(before, data.Transactions);
    }

    [Fact]
    public void ImportDetectsRefundsAndRepeatedImportPreservesManualOverride()
    {
        var data = new ExpenseData();
        var bytes = Encoding.UTF8.GetBytes("data;kwota;waluta;opis\n2026-12-01;+129,99;PLN;ALLEGRO ZWROT");
        var importer = new CsvImporter();
        Assert.Equal(1, importer.Import(bytes, data).ImportedCount);
        Assert.True(Assert.Single(data.Transactions).IsRefund);
        new ExpenseService(data).SetRefund(1, false);
        Assert.True(importer.Import(bytes, data).AlreadyImported);
        Assert.False(Assert.Single(data.Transactions).IsRefund);
    }

    [Fact]
    public void SettlementRefundReversesPurchaseIncludingRemainingCents()
    {
        var data = new ExpenseData { Residents = ["Anna", "Bartek", "Celina"] };
        data.Transactions.AddRange([
            new(new(2026, 12, 1), -10m, "PLN", "Zakup"),
            new(new(2026, 12, 2), 10m, "PLN", "ZWROT")
        ]);
        var service = new SettlementService(data);
        service.Assign([1, 2], "Celina");
        var result = service.Settle(2026, 12);
        Assert.All(result.Residents, resident =>
        {
            Assert.Equal(0m, resident.Paid);
            Assert.Equal(0m, resident.Owed);
            Assert.Equal(0m, resident.Balance);
        });
        Assert.Empty(result.Transfers);
        Assert.Equal(0, result.SkippedCount);
    }

    [Fact]
    public void SettlementUsesRefundsOwnMonthPayerWeightsAndAllowsNegativeAmounts()
    {
        var data = new ExpenseData { Residents = ["Anna", "Bartek", "Celina"] };
        data.Transactions.AddRange([
            new(new(2026, 11, 1), -10m, "PLN", "Zakup"),
            new(new(2026, 12, 2), 2m, "EUR", "ZWROT"),
            new(new(2026, 12, 3), 1m, "PLN", "ZWROT nieprzypisany"),
            new(new(2026, 12, 4), 1000m, "PLN", "Pensja")
        ]);
        var service = new SettlementService(data);
        service.Assign([1], "Anna");
        service.Assign([2], "Bartek", "Anna=2;Celina=1");
        var result = service.Settle(2026, 12);
        Assert.Equal(-9m, result.Residents.Sum(resident => resident.Paid));
        Assert.Equal(-9m, result.Residents.Sum(resident => resident.Owed));
        Assert.Equal(-9m, Assert.Single(result.Residents, resident => resident.Resident == "Bartek").Paid);
        Assert.Equal(-6m, Assert.Single(result.Residents, resident => resident.Resident == "Anna").Owed);
        Assert.Equal(-3m, Assert.Single(result.Residents, resident => resident.Resident == "Celina").Owed);
        Assert.Contains(new SettlementTransfer("Bartek", "Anna", 6m), result.Transfers);
        Assert.Contains(new SettlementTransfer("Bartek", "Celina", 3m), result.Transfers);
        Assert.Equal(1, result.SkippedCount);
        Assert.Equal(-1m, result.SkippedAmount);
        Assert.Equal(10m, service.Settle(2026, 11).Residents.Sum(resident => resident.Paid));
    }

    [Fact]
    public void UnmarkingRefundPreservesAssignmentButExcludesItFromSettlement()
    {
        var data = new ExpenseData { Residents = ["Anna"] };
        data.Transactions.Add(new(new(2026, 12, 1), 10m, "PLN", "ZWROT"));
        var household = new SettlementService(data);
        household.Assign([1], "Anna");
        var expenses = new ExpenseService(data);
        expenses.SetRefund(1, false);
        Assert.Equal("Anna", data.Transactions[0].Payer);
        Assert.Equal(0m, Assert.Single(household.Settle(2026, 12).Residents).Paid);
        Assert.Throws<ArgumentException>(() => household.Assign([1], "Anna"));
        expenses.SetRefund(1, true);
        Assert.Equal(-10m, Assert.Single(household.Settle(2026, 12).Residents).Paid);
    }

    [Fact]
    public void MissingRefundRateBlocksReportAndSettlementButIncomeIsIgnored()
    {
        var data = new ExpenseData();
        data.Transactions.Add(new(new(2026, 12, 1), 10m, "CHF", "Pensja"));
        Assert.Empty(new ExpenseService(data).Report(2026, 12));
        Assert.Equal(0, new SettlementService(data).Settle(2026, 12).SkippedCount);
        data.Transactions.Add(new(new(2026, 12, 2), 10m, "CHF", "ZWROT"));
        Assert.Contains("Brak kursu waluty CHF", Assert.Throws<InvalidDataException>(() => new ExpenseService(data).Report(2026, 12)).Message);
        Assert.Contains("Brak kursu waluty CHF", Assert.Throws<InvalidDataException>(() => new SettlementService(data).Settle(2026, 12)).Message);
    }

    [Fact]
    public void ForecastRemainsCyclesOnlyDespiteRefundsInEitherMonth()
    {
        var data = new ExpenseData();
        var recurring = new RecurringExpenseService(data);
        recurring.Add("Netflix", 50m, "PLN", "Rozrywka", Recurrence.Monthly, new(2026, 12, 1));
        data.Transactions.AddRange([
            new(new(2026, 12, 2), 10m, "PLN", "ZWROT"),
            new(new(2027, 1, 2), 20m, "CHF", "ZWROT"),
            new(new(2027, 1, 3), -100m, "PLN", "Bank")
        ]);
        Assert.Equal(50m, Assert.Single(recurring.Forecast(new(2026, 12, 1))).Amount);
    }
}
