namespace Wydatki.Tests;

public sealed class BudgetUsageTests
{
    [Theory]
    [InlineData("0", "0", "0%", "green", "0")]
    [InlineData("79.49", "79.49", "79%", "green", "79.49")]
    [InlineData("79.5", "79.5", "80%", "green", "79.5")]
    [InlineData("80", "80", "80%", "yellow", "80")]
    [InlineData("83", "83", "83%", "yellow", "83")]
    [InlineData("100", "100", "100%", "yellow", "100")]
    [InlineData("100.01", "100.01", "100%", "red", "100")]
    [InlineData("124", "124", "124%", "red", "100")]
    public void CalculatesPercentageColorAndCappedWidth(string amount, string percent, string label, string color, string width)
    {
        var total = new CategoryTotal("Jedzenie", ExpenseService.ParseAmount(amount), 100m);

        Assert.Equal(ExpenseService.ParseAmount(percent), total.BudgetUsagePercent);
        Assert.Equal(label, total.BudgetUsageLabel);
        Assert.Equal(color, total.BudgetUsageColor);
        Assert.Equal(ExpenseService.ParseAmount(width), total.BudgetBarWidth);
    }

    [Fact]
    public void CalculatesPercentageRelativeToBudget()
    {
        var total = new CategoryTotal("Jedzenie", 12.5m, 50m);

        Assert.Equal(25m, total.BudgetUsagePercent);
        Assert.Equal("25%", total.BudgetUsageLabel);
        Assert.Equal(25m, total.BudgetBarWidth);
    }

    [Fact]
    public void MissingBudgetHasNoPercentageOrColor()
    {
        var total = new CategoryTotal("Jedzenie", 124m, null);

        Assert.Null(total.BudgetUsagePercent);
        Assert.Null(total.BudgetUsageColor);
        Assert.Equal(0m, total.BudgetBarWidth);
        Assert.False(total.IsOverBudget);
    }

    [Theory]
    [InlineData(0, "green", 0, false)]
    [InlineData(1, "red", 100, true)]
    public void ZeroBudgetHasUndefinedPercentageWithoutDivisionByZero(int amount, string color, int width, bool overBudget)
    {
        var total = new CategoryTotal("Jedzenie", amount, 0m);

        Assert.Null(total.BudgetUsagePercent);
        Assert.Equal("— (budżet 0 PLN)", total.BudgetUsageLabel);
        Assert.Equal(color, total.BudgetUsageColor);
        Assert.Equal((decimal)width, total.BudgetBarWidth);
        Assert.Equal(overBudget, total.IsOverBudget);
    }
}
