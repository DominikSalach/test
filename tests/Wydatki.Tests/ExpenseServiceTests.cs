using System.Globalization;

namespace Wydatki.Tests;

public sealed class ExpenseServiceTests
{
    [Fact]
    public void ReportIncludesOnlyNegativeAmountsInRequestedMonthAndConvertsCurrencies()
    {
        var data = new ExpenseData();
        data.Transactions.AddRange([
            new(new DateOnly(2026, 12, 1), -12.50m, "PLN", "BIEDRONKA"),
            new(new DateOnly(2026, 12, 2), -10m, "EUR", "Biedronka"),
            new(new DateOnly(2026, 12, 3), -2m, "USD", "Inny sklep"),
            new(new DateOnly(2026, 12, 4), 500m, "PLN", "Biedronka"),
            new(new DateOnly(2026, 12, 5), 0m, "PLN", "Biedronka"),
            new(new DateOnly(2026, 11, 1), -100m, "PLN", "Biedronka"),
            new(new DateOnly(2025, 12, 1), -200m, "PLN", "Biedronka")
        ]);
        var service = new ExpenseService(data);
        service.AddRule("biedronka", "Jedzenie");
        service.SetBudget("Jedzenie", 50m);
        service.SetBudget("Transport", 100m);

        var totals = service.Report(2026, 12);

        var food = Assert.Single(totals, total => total.Category == "Jedzenie");
        Assert.Equal(57.50m, food.Amount);
        Assert.True(food.IsOverBudget);
        Assert.Equal(8m, Assert.Single(totals, total => total.Category == ExpenseData.Uncategorized).Amount);
        var transport = Assert.Single(totals, total => total.Category == "Transport");
        Assert.Equal(0m, transport.Amount);
        Assert.False(transport.IsOverBudget);
    }

    [Fact]
    public void FirstMatchingRuleWinsAndRulesApplyToPreviouslyImportedTransactions()
    {
        var data = new ExpenseData();
        data.Transactions.Add(new(new DateOnly(2026, 12, 1), -10m, "PLN", "Biedronka sklep"));
        var service = new ExpenseService(data);
        Assert.Equal(ExpenseData.Uncategorized, Assert.Single(service.Report(2026, 12)).Category);
        service.AddRule("BIEDRONKA", "Jedzenie");
        service.AddRule("sklep", "Zakupy");

        Assert.Equal("Jedzenie", Assert.Single(service.Report(2026, 12)).Category);
    }

    [Fact]
    public void CategoryAndBudgetNamesAreCaseInsensitive()
    {
        var data = new ExpenseData();
        var service = new ExpenseService(data);
        service.AddCategory(" Jedzenie ");
        service.AddRule("sklep", "JEDZENIE");
        service.SetBudget("jedzenie", 10m);
        service.SetBudget("Jedzenie", 20m);

        Assert.Equal(new[] { ExpenseData.Uncategorized, "Jedzenie" }, data.Categories);
        Assert.Equal("Jedzenie", Assert.Single(data.Rules).Category);
        Assert.Equal(20m, Assert.Single(data.Budgets).Value);
    }

    [Theory]
    [InlineData("12,50", "12.50")]
    [InlineData("-12,50", "-12.50")]
    [InlineData("-1.234,56", "-1234.56")]
    [InlineData("+1.234.567,89", "1234567.89")]
    [InlineData("-1 234,56", "-1234.56")]
    [InlineData("-1\u00a0234,56", "-1234.56")]
    [InlineData("-1\u202f234,56", "-1234.56")]
    [InlineData("+12.50", "12.50")]
    public void ParsesAmountsIndependentlyOfCurrentCulture(string text, string expected)
    {
        var previousCulture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");
            Assert.Equal(decimal.Parse(expected, CultureInfo.InvariantCulture), ExpenseService.ParseAmount(text));
        }
        finally
        {
            CultureInfo.CurrentCulture = previousCulture;
        }
    }

    [Theory]
    [InlineData("")]
    [InlineData("abc")]
    [InlineData("12,34.56")]
    [InlineData("1,2,3")]
    [InlineData("1e3")]
    [InlineData("-1.23,56")]
    [InlineData("-1234.567,89")]
    [InlineData("-1..234,56")]
    public void RejectsInvalidAmounts(string text) => Assert.Throws<FormatException>(() => ExpenseService.ParseAmount(text));

    [Fact]
    public void RoundsCategorySumOnlyOnceAndDoesNotWarnAtExactBudget()
    {
        var data = new ExpenseData();
        data.Transactions.AddRange([
            new(new DateOnly(2026, 12, 1), -0.01m, "EUR", "Sklep"),
            new(new DateOnly(2026, 12, 1), -0.01m, "EUR", "Sklep")
        ]);
        var service = new ExpenseService(data);
        service.SetRate("eur", 4.5m);
        service.SetBudget(ExpenseData.Uncategorized, 0.09m);

        var total = Assert.Single(service.Report(2026, 12));

        Assert.Equal(0.09m, total.Amount);
        Assert.False(total.IsOverBudget);
    }

    [Fact]
    public void MissingRateFailsRatherThanSilentlyUnderreporting()
    {
        var data = new ExpenseData();
        data.Transactions.Add(new(new DateOnly(2026, 12, 1), -10m, "CHF", "Sklep"));
        var service = new ExpenseService(data);

        Assert.Contains("CHF", Assert.Throws<InvalidDataException>(() => service.Report(2026, 12)).Message);
        service.SetRate("chf", 4.75m);
        Assert.Equal(47.50m, Assert.Single(service.Report(2026, 12)).Amount);
    }

    [Fact]
    public void RejectsInvalidConfigurationWithoutMutatingState()
    {
        var data = new ExpenseData();
        var service = new ExpenseService(data);

        Assert.Throws<ArgumentException>(() => service.AddCategory(" "));
        Assert.Throws<ArgumentException>(() => service.AddRule(" ", "Jedzenie"));
        Assert.Throws<ArgumentException>(() => service.SetBudget("Jedzenie", -1m));
        Assert.Throws<ArgumentException>(() => service.SetRate("PLN", 2m));
        Assert.Throws<ArgumentException>(() => service.SetRate("EUR", 0m));
        Assert.Throws<ArgumentException>(() => service.SetRate("12", 1m));
        Assert.Single(data.Categories);
        Assert.Empty(data.Rules);
        Assert.Empty(data.Budgets);
        Assert.Equal(1m, data.ExchangeRates["PLN"]);
    }
}
