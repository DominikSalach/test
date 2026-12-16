namespace Wydatki.Tests;

public sealed class BudgetUsageTests
{
    [Fact]
    public void TinyBudgetBelowEightyPercentStaysGreen()
    {
        var total = new CategoryTotal("Jedzenie", 0.0000000000000000000000000003m,
            0.0000000000000000000000000004m);
        var usage = new BudgetUsageAdapter(total);

        Assert.Equal(75m, usage.Percent);
        Assert.Equal("75%", usage.Label);
        Assert.Equal(75m, usage.BarWidth);
        Assert.Equal("green", usage.Color);
    }

    [Theory]
    [InlineData("0.0000000000000000000000000003", "0.0000000000000000000000000005", "green")]
    [InlineData("0.0000000000000000000000000004", "0.0000000000000000000000000005", "yellow")]
    [InlineData("0.0000000000000000000000000005", "0.0000000000000000000000000005", "yellow")]
    [InlineData("0.0000000000000000000000000006", "0.0000000000000000000000000005", "red")]
    [InlineData("63382530011411470074835160267", "79228162514264337593543950334", "green")]
    [InlineData("63382530011411470074835160268", "79228162514264337593543950334", "yellow")]
    [InlineData("79228162514264337593543950335", "79228162514264337593543950335", "yellow")]
    public void ColorUsesExactEightyPercentThreshold(string amount, string budget, string color)
    {
        var total = new CategoryTotal("Jedzenie", ExpenseService.ParseAmount(amount), ExpenseService.ParseAmount(budget));
        var usage = new BudgetUsageAdapter(total);

        Assert.Equal(color, usage.Color);
    }

    [Theory]
    [InlineData("1", "0.0000000000000000000000000001", "1000000000000000000000000000000%")]
    [InlineData("100", "0.0000000000000000000000000001", "100000000000000000000000000000000%")]
    [InlineData("1", "0.0000000000000000000000000003", "333333333333333333333333333333%")]
    [InlineData("2", "0.0000000000000000000000000003", "666666666666666666666666666667%")]
    [InlineData("79228162514264337593543950335", "1", "7922816251426433759354395033500%")]
    public void OutOfRangePercentageKeepsActualLabelAndFullRedBar(string amount, string budget, string label)
    {
        var total = new CategoryTotal("Jedzenie", ExpenseService.ParseAmount(amount), ExpenseService.ParseAmount(budget));
        var usage = new BudgetUsageAdapter(total);

        Assert.Null(usage.Percent);
        Assert.Equal(label, usage.Label);
        Assert.Equal(100m, usage.BarWidth);
        Assert.Equal("red", usage.Color);
        Assert.True(total.IsOverBudget);
    }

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
        var usage = new BudgetUsageAdapter(total);

        Assert.Equal(ExpenseService.ParseAmount(percent), usage.Percent);
        Assert.Equal(label, usage.Label);
        Assert.Equal(color, usage.Color);
        Assert.Equal(ExpenseService.ParseAmount(width), usage.BarWidth);
    }

    [Fact]
    public void CalculatesPercentageRelativeToBudget()
    {
        var total = new CategoryTotal("Jedzenie", 12.5m, 50m);
        var usage = new BudgetUsageAdapter(total);

        Assert.Equal(25m, usage.Percent);
        Assert.Equal("25%", usage.Label);
        Assert.Equal(25m, usage.BarWidth);
    }

    [Fact]
    public void MissingBudgetHasNoPercentageOrColor()
    {
        var total = new CategoryTotal("Jedzenie", 124m, null);
        var usage = new BudgetUsageAdapter(total);

        Assert.Null(usage.Percent);
        Assert.Null(usage.Color);
        Assert.Equal(0m, usage.BarWidth);
        Assert.False(total.IsOverBudget);
    }

    [Theory]
    [InlineData(0, "green", 0, false)]
    [InlineData(1, "red", 100, true)]
    public void ZeroBudgetHasUndefinedPercentageWithoutDivisionByZero(int amount, string color, int width, bool overBudget)
    {
        var total = new CategoryTotal("Jedzenie", amount, 0m);
        var usage = new BudgetUsageAdapter(total);

        Assert.Null(usage.Percent);
        Assert.Equal("— (budżet 0 PLN)", usage.Label);
        Assert.Equal(color, usage.Color);
        Assert.Equal((decimal)width, usage.BarWidth);
        Assert.Equal(overBudget, total.IsOverBudget);
    }

    [Fact]
    public void AdapterDoesNotChangeCategoryAmountsOrBudget()
    {
        var total = new CategoryTotal("Jedzenie", 124m, 100m);
        var usage = new BudgetUsageAdapter(total);

        Assert.Equal(124m, usage.Percent);
        Assert.Equal(100m, usage.BarWidth);
        Assert.Equal("124%", usage.Label);
        Assert.Equal("red", usage.Color);
        Assert.Equal(new CategoryTotal("Jedzenie", 124m, 100m), total);
        Assert.True(total.IsOverBudget);
    }
}
