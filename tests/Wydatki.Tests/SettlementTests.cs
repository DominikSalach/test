namespace Wydatki.Tests;

public sealed class SettlementTests
{
    private static ExpenseData Household(params string[] residents) => new() { Residents = [.. residents] };
    private static Transaction Expense(decimal amount, string currency = "PLN", int month = 12) =>
        new(new DateOnly(2026, month, 1), -amount, currency, "Zakup");

    [Fact]
    public void AddsResidentsIdempotentlyAndRejectsEmptyOrReservedNames()
    {
        var data = new ExpenseData();
        var service = new SettlementService(data);
        Assert.Equal("Anna", service.AddResident(" Anna "));
        Assert.Equal("Anna", service.AddResident("anna"));
        Assert.Single(data.Residents);
        Assert.Throws<ArgumentException>(() => service.AddResident(" "));
        Assert.Throws<ArgumentException>(() => service.AddResident("Anna=2"));
        Assert.Throws<ArgumentException>(() => service.AddResident("Anna;Bartek"));
    }

    [Fact]
    public void EqualSplitFreezesParticipantsAndBalancesExactlyToTheCent()
    {
        var data = Household("Anna", "Bartek", "Celina");
        data.Transactions.Add(Expense(10m));
        var service = new SettlementService(data);
        service.Assign([1], "anna");
        service.AddResident("Daniel");
        var result = service.Settle(2026, 12);

        Assert.Equal(new[] { 3.34m, 3.33m, 3.33m, 0m }, result.Residents.Select(resident => resident.Owed));
        Assert.Equal(new[] { 10m, 0m, 0m, 0m }, result.Residents.Select(resident => resident.Paid));
        Assert.Equal(2, result.Transfers.Count);
        Assert.Equal(0m, result.Residents.Sum(resident => resident.Balance));
        AssertFullySettled(result);
        Assert.Equal(result.Transfers, service.Settle(2026, 12).Transfers);
    }

    [Fact]
    public void WeightedSubsetAllocatesAllRemainingCentsToPayerOutsideParticipants()
    {
        var data = Household("Anna", "Bartek", "Celina");
        data.Transactions.Add(Expense(0.05m));
        var service = new SettlementService(data);
        service.Assign([1], "Celina", "Bartek=1;Anna=2");
        var result = service.Settle(2026, 12);

        Assert.Equal(new[] { 0.03m, 0.01m, 0.01m }, result.Residents.Select(resident => resident.Owed));
        Assert.Equal(0.05m, result.Residents[2].Paid);
        AssertFullySettled(result);
    }

    [Theory]
    [InlineData("Anna=0")]
    [InlineData("Anna=-1")]
    [InlineData("Anna=abc")]
    [InlineData("Anna=1;anna=2")]
    [InlineData("Nieznany=1")]
    [InlineData("Anna=1=2")]
    [InlineData("Anna;")]
    public void InvalidWeightsDoNotMutateAnyTransaction(string weights)
    {
        var data = Household("Anna", "Bartek");
        data.Transactions.AddRange([Expense(10m), Expense(5m)]);
        var before = data.Transactions.ToArray();
        Assert.ThrowsAny<Exception>(() => new SettlementService(data).Assign([1, 2], "Anna", weights));
        Assert.Equal(before, data.Transactions);
    }

    [Fact]
    public void BatchAssignmentIsAtomicAndCanReplaceExistingAssignment()
    {
        var data = Household("Anna", "Bartek");
        data.Transactions.AddRange([Expense(10m), Expense(5m), Expense(-100m)]);
        var service = new SettlementService(data);
        Assert.Throws<ArgumentException>(() => service.Assign([1, 4], "Anna"));
        Assert.Throws<ArgumentException>(() => service.Assign([1, 3], "Anna"));
        Assert.Throws<ArgumentException>(() => service.Assign([], "Anna"));
        Assert.Throws<ArgumentException>(() => service.Assign([1], "Nieznany"));
        Assert.All(data.Transactions, transaction => Assert.Null(transaction.Payer));
        service.Assign([1, 2, 2], "Anna", "Anna;Bartek");
        service.Assign([2], "Bartek", "Bartek");
        Assert.Equal("Anna", data.Transactions[0].Payer);
        Assert.Equal("Bartek", data.Transactions[1].Payer);
        Assert.Single(data.Transactions[1].Shares!);
        Assert.Equal(new[] { 5m, 10m }, service.Settle(2026, 12).Residents.Select(resident => resident.Owed));
    }

    [Fact]
    public void ForeignCurrencyRoundsEachPurchaseAndSkippedExpensesHaveCountAndPlnTotal()
    {
        var data = Household("Anna", "Bartek", "Celina");
        data.Transactions.AddRange([Expense(0.01m, "EUR"), Expense(2m, "USD"), Expense(3m),
            Expense(100m, month: 11), Expense(-100m), Expense(0m)]);
        var service = new SettlementService(data);
        service.Assign([1], "Anna");
        var result = service.Settle(2026, 12);
        Assert.Equal(0.05m, result.Residents.Sum(resident => resident.Paid));
        Assert.Equal(new[] { 0.03m, 0.01m, 0.01m }, result.Residents.Select(resident => resident.Owed));
        Assert.Equal(2, result.SkippedCount);
        Assert.Equal(11m, result.SkippedAmount);
        AssertFullySettled(result);
        data.ExchangeRates["EUR"] = 5.5m;
        Assert.Equal(0.06m, service.Settle(2026, 12).Residents.Sum(resident => resident.Paid));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void MissingCurrencyRateFailsWithoutReturningAPartialSettlement(bool assigned)
    {
        var data = Household("Anna");
        data.Transactions.AddRange([Expense(10m), Expense(10m, "CHF")]);
        var service = new SettlementService(data);
        if (assigned) service.Assign([1, 2], "Anna");
        var exception = Assert.Throws<InvalidDataException>(() => service.Settle(2026, 12));
        Assert.Contains("Brak kursu waluty CHF", exception.Message);
    }

    [Fact]
    public void PartialAssignmentsAreSkippedRatherThanSilentlyDefaulted()
    {
        var data = Household("Anna", "Bartek");
        data.Transactions.AddRange([
            Expense(1m) with { Payer = "Anna" },
            Expense(2m) with { Shares = [new("Anna", 1m)] },
            Expense(3m) with { Payer = "Anna", Shares = [] },
            Expense(4m)
        ]);
        var service = new SettlementService(data);
        service.Assign([4], "Anna");
        var result = service.Settle(2026, 12);
        Assert.Equal(3, result.SkippedCount);
        Assert.Equal(6m, result.SkippedAmount);
        Assert.Equal(4m, result.Residents.Sum(resident => resident.Paid));
        Assert.Equal(new[] { 2m, 2m }, result.Residents.Select(resident => resident.Owed));
        AssertFullySettled(result);
    }

    [Theory]
    [InlineData("0.01", "0.00", "0.00", "0.01")]
    [InlineData("0.02", "0.00", "0.00", "0.02")]
    [InlineData("0.03", "0.01", "0.01", "0.01")]
    [InlineData("10.00", "3.33", "3.33", "3.34")]
    public void EqualSharesAllocateAllRemainingCentsToPayerNotResidentOrInputOrder(string amount, string first, string second, string third)
    {
        var data = Household("Anna", "Bartek", "Celina");
        data.Transactions.Add(Expense(ExpenseService.ParseAmount(amount)));
        var service = new SettlementService(data);
        service.Assign([1], "Celina", "Bartek;Celina;Anna");
        var result = service.Settle(2026, 12);
        Assert.Equal(new[] { first, second, third }.Select(ExpenseService.ParseAmount), result.Residents.Select(resident => resident.Owed));
        AssertFullySettled(result);
    }

    [Fact]
    public void WeightedSharesGiveRemainderToPayerEvenWhenAnotherParticipantHasLargerFraction()
    {
        var data = Household("Anna", "Bartek", "Celina");
        data.Transactions.Add(Expense(0.05m));
        var service = new SettlementService(data);
        service.Assign([1], "Anna", "Anna=2;Bartek=1");
        var result = service.Settle(2026, 12);
        Assert.Equal(new[] { 0.04m, 0.01m, 0m }, result.Residents.Select(resident => resident.Owed));
        AssertFullySettled(result);
    }

    [Fact]
    public void RemaindersAreAssignedPerPurchaseAndChangeWithPayerNotResidentOrder()
    {
        foreach (var residents in new[] { new[] { "Anna", "Bartek", "Celina" }, new[] { "Celina", "Bartek", "Anna" } })
        {
            var data = Household(residents);
            data.Transactions.AddRange([Expense(0.02m), Expense(0.02m)]);
            var service = new SettlementService(data);
            service.Assign([1], "Anna");
            service.Assign([2], "Bartek");
            var result = service.Settle(2026, 12);
            Assert.Equal(0.02m, result.Residents.Single(resident => resident.Resident == "Anna").Owed);
            Assert.Equal(0.02m, result.Residents.Single(resident => resident.Resident == "Bartek").Owed);
            Assert.Equal(0m, result.Residents.Single(resident => resident.Resident == "Celina").Owed);
            Assert.Empty(result.Transfers);
            AssertFullySettled(result);
        }
    }

    [Fact]
    public void EmptyMonthAndAlreadyBalancedPurchasesNeedNoTransfers()
    {
        var data = Household("Anna", "Bartek");
        var service = new SettlementService(data);
        Assert.Empty(service.Settle(2026, 12).Transfers);
        data.Transactions.AddRange([Expense(10m), Expense(10m)]);
        service.Assign([1], "Anna");
        service.Assign([2], "Bartek");
        Assert.Empty(service.Settle(2026, 12).Transfers);
        Assert.Throws<ArgumentOutOfRangeException>(() => service.Settle(2026, 13));
        Assert.Empty(new SettlementService(new ExpenseData()).Settle(2026, 12).Residents);
    }

    [Fact]
    public void FindsTrueMinimumInsteadOfGreedyTransfers()
    {
        var data = Household("D8", "D7", "D5", "C12", "C8");
        data.Transactions.AddRange([Expense(8m), Expense(7m), Expense(5m)]);
        var service = new SettlementService(data);
        service.Assign([1], "C8", "D8");
        service.Assign([2], "C12", "D7");
        service.Assign([3], "C12", "D5");
        var result = service.Settle(2026, 12);
        Assert.Equal(3, result.Transfers.Count);
        AssertFullySettled(result);
    }

    [Fact]
    public void TransferMinimumMatchesIndependentZeroSumPartitionOracle()
    {
        var random = new Random(1234);
        for (var sample = 0; sample < 60; sample++)
        {
            var data = Household("A", "B", "C", "D", "E", "F");
            var service = new SettlementService(data);
            for (var purchase = 0; purchase < 8; purchase++)
            {
                data.Transactions.Add(Expense(random.Next(1, 10) / 100m));
                service.Assign([purchase + 1], data.Residents[random.Next(6)], data.Residents[random.Next(6)]);
            }
            var result = service.Settle(2026, 12);
            var balances = result.Residents.Where(resident => resident.Balance != 0).Select(resident => resident.Balance).ToArray();
            var groups = new int[1 << balances.Length];
            for (var mask = 1; mask < groups.Length; mask++)
            {
                var total = Enumerable.Range(0, balances.Length).Where(index => (mask & (1 << index)) != 0).Sum(index => balances[index]);
                for (var index = 0; index < balances.Length; index++)
                    if ((mask & (1 << index)) != 0)
                        groups[mask] = Math.Max(groups[mask], groups[mask ^ (1 << index)]);
                if (total == 0) groups[mask]++;
            }
            Assert.Equal(balances.Length - groups[^1], result.Transfers.Count);
            AssertFullySettled(result);
        }
    }

    [Fact]
    public void LoadsLegacyJsonAndPreservesAllDataAfterAssignmentAndExport()
    {
        using var directory = new TestDirectory();
        var path = directory.Write("old.json", """
            {"transactions":[{"date":"2026-12-01","amount":-10,"currency":"PLN","description":"Żywność"}],
             "importedFiles":["hash"],"categories":["Bez kategorii","Jedzenie"],
             "rules":[{"contains":"Żywność","category":"Jedzenie"}],"budgets":{"Jedzenie":100},"exchangeRates":{"PLN":1,"EUR":4.5}}
            """);
        var store = new JsonStore();
        var data = store.Load(path);
        Assert.Empty(data.Residents);
        Assert.Null(data.Transactions[0].Payer);
        Assert.Equal(10m, new SettlementService(data).Settle(2026, 12).SkippedAmount);
        var service = new SettlementService(data);
        service.AddResident("Anna");
        service.AddResident("Bartek");
        service.Assign([1], "Anna");
        store.Save(path, data);
        var loaded = store.Load(path);
        Assert.Equal(data.Residents, loaded.Residents);
        Assert.Equal(data.Transactions[0].Shares, loaded.Transactions[0].Shares);
        Assert.Equal("Anna", loaded.Transactions[0].Payer);
        Assert.Equal("Żywność", loaded.Transactions[0].Description);
        Assert.Equal(data.ImportedFiles, loaded.ImportedFiles);
        Assert.Equal(data.Categories, loaded.Categories);
        Assert.Equal(data.Rules, loaded.Rules);
        Assert.Equal(data.Budgets, loaded.Budgets);
        Assert.Equal(data.ExchangeRates, loaded.ExchangeRates);
        AssertFullySettled(new SettlementService(loaded).Settle(2026, 12));
    }

    [Theory]
    [InlineData("{\"residents\":null}")]
    [InlineData("{\"residents\":[\"Anna\",\"anna\"]}")]
    [InlineData("{\"residents\":[\"Anna=2\"]}")]
    [InlineData("{\"transactions\":[{\"date\":\"2026-12-01\",\"amount\":-1,\"currency\":\"PLN\",\"description\":\"Zakup\",\"payer\":\"Anna\"}]}")]
    [InlineData("{\"residents\":[\"Anna\"],\"transactions\":[{\"date\":\"2026-12-01\",\"amount\":-1,\"currency\":\"PLN\",\"description\":\"Zakup\",\"shares\":[{\"resident\":\"Anna\",\"weight\":0}]}]}")]
    public void RejectsInvalidHouseholdJsonWithoutOverwriting(string json)
    {
        using var directory = new TestDirectory();
        var path = directory.Write("bad.json", json);
        Assert.Throws<InvalidDataException>(() => new JsonStore().Load(path));
        Assert.Equal(json, File.ReadAllText(path));
    }

    private static void AssertFullySettled(SettlementResult result)
    {
        var balances = result.Residents.ToDictionary(resident => resident.Resident, resident => resident.Balance);
        foreach (var transfer in result.Transfers)
        {
            Assert.True(transfer.Amount > 0);
            Assert.Equal(transfer.Amount, decimal.Round(transfer.Amount, 2));
            balances[transfer.From] += transfer.Amount;
            balances[transfer.To] -= transfer.Amount;
        }
        Assert.All(balances.Values, balance => Assert.Equal(0m, balance));
    }
}
