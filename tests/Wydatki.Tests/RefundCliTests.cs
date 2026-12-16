namespace Wydatki.Tests;

public sealed class RefundCliTests
{
    [Theory]
    [InlineData("ALLEGRO ZWROT")]
    [InlineData("ALLEGRO zwrotu")]
    [InlineData("ALLEGRO ZWROTY")]
    public void ImportReportListAssignSettleAndManualOverridesWorkAcrossReloads(string description)
    {
        using var directory = new TestDirectory();
        var path = directory.FilePath("data.json");
        var csv = directory.Write("bank.csv", $"data;kwota;waluta;opis\n2026-12-01;-100;PLN;ALLEGRO\n2026-12-02;40;PLN;{description}\n2026-12-03;10;PLN;ALLEGRO korekta\n2026-12-04;2000;PLN;Pensja");
        using var output = new StringWriter();
        using var error = new StringWriter();
        int Run(params string[] command) => Cli.Run(["--data", path, .. command], output, error);
        Assert.Equal(0, Run("import", csv));
        Assert.Equal(0, Run("rule", "ALLEGRO", "Zakupy"));
        Assert.Equal(0, Run("budget", "Zakupy", "80"));
        Assert.Equal(0, Run("report", "2026-12"));
        Assert.Contains("Zakupy: 60,00 PLN / budżet 80,00 PLN (75%)", output.ToString());
        Assert.Equal(0, Run("transactions", "2026-12"));
        Assert.Contains($"{description} [Zwrot] 40,00 PLN", output.ToString());
        Assert.Equal(0, Run("refund", "3", "on"));
        Assert.Equal(0, Run("resident", "Anna"));
        Assert.Equal(0, Run("resident", "Bartek"));
        Assert.Equal(0, Run("assign", "1,2,3", "Anna"));
        Assert.Equal(0, Run("settle", "2026-12"));
        Assert.Contains("Anna: zapłacił 50,00 PLN; powinien 25,00 PLN; saldo 25,00 PLN", output.ToString());
        Assert.Equal(0, Run("refund", "2", "off"));
        Assert.False(new JsonStore().Load(path).Transactions[1].IsRefund);
        Assert.Equal(90m, Assert.Single(new ExpenseService(new JsonStore().Load(path)).Report(2026, 12)).Amount);
        var export = directory.FilePath("export.json");
        Assert.Equal(0, Run("export", export));
        Assert.True(new JsonStore().Load(export).Transactions[2].IsRefund);
        Assert.Empty(error.ToString());
    }

    [Theory]
    [InlineData("1", "on")]
    [InlineData("2", "on")]
    [InlineData("3", "maybe")]
    [InlineData("99", "off")]
    [InlineData("x", "on")]
    public void InvalidRefundCommandLeavesFileUntouched(string number, string flag)
    {
        using var directory = new TestDirectory();
        var path = directory.FilePath("data.json");
        var data = new ExpenseData();
        data.Transactions.AddRange([
            new(new(2026, 12, 1), -10m, "PLN", "Zakup"),
            new(new(2026, 12, 2), 0m, "PLN", "Zero"),
            new(new(2026, 12, 3), 10m, "PLN", "ZWROT")
        ]);
        new JsonStore().Save(path, data);
        var before = File.ReadAllText(path);
        using var output = new StringWriter();
        using var error = new StringWriter();
        Assert.Equal(1, Cli.Run(["--data", path, "refund", number, flag], output, error));
        Assert.Contains("Błąd:", error.ToString());
        Assert.Equal(before, File.ReadAllText(path));
    }
}
