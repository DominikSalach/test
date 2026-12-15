namespace Wydatki.Tests;

public sealed class HouseholdCliTests
{
    [Fact]
    public void SettlementChargesRemainingCentsToPayerAddedLast()
    {
        using var directory = new TestDirectory();
        var path = directory.FilePath("data.json");
        var csv = directory.Write("bank.csv", "data;kwota;waluta;opis\n2026-12-01;-10;PLN;Zakup");
        using var output = new StringWriter();
        using var error = new StringWriter();
        int Run(params string[] command) => Cli.Run(["--data", path, .. command], output, error);
        foreach (var resident in new[] { "Anna", "Bartek", "Celina" })
            Assert.Equal(0, Run("resident", resident));
        Assert.Equal(0, Run("import", csv));
        Assert.Equal(0, Run("assign", "1", "Celina"));
        Assert.Equal(0, Run("settle", "2026-12"));
        Assert.Contains("Celina: zapłacił 10,00 PLN; powinien 3,34 PLN; saldo 6,66 PLN", output.ToString());
        Assert.Contains("Anna → Celina: 3,33 PLN", output.ToString());
        Assert.Contains("Bartek → Celina: 3,33 PLN", output.ToString());
        Assert.Empty(error.ToString());
    }

    [Fact]
    public void ImportsListsBatchAssignsSettlesAndExportsSharedFile()
    {
        using var directory = new TestDirectory();
        var path = directory.FilePath("data.json");
        var csv = directory.Write("bank.csv", "data;kwota;waluta;opis\n2026-12-01;-10;PLN;Chleb\n2026-12-02;-2;EUR;Ser\n2026-12-03;-5;PLN;Nieprzypisany");
        using var output = new StringWriter();
        using var error = new StringWriter();
        int Run(params string[] command) => Cli.Run(["--data", path, .. command], output, error);
        Assert.Equal(0, Run("resident", "Anna"));
        Assert.Equal(0, Run("resident", "Bartek"));
        Assert.Equal(0, Run("residents"));
        Assert.Contains("Bartek", output.ToString());
        Assert.Equal(0, Run("import", csv));
        Assert.Equal(0, Run("transactions", "2026-12"));
        Assert.Contains("1: 2026-12-01 Chleb", output.ToString());
        Assert.Equal(0, Run("assign", "1,2", "Anna", "Anna=2;Bartek=1"));
        Assert.Equal(0, Run("settle", "2026-12"));
        Assert.Contains("Anna: zapłacił 19,00 PLN; powinien 12,67 PLN; saldo 6,33 PLN", output.ToString());
        Assert.Contains("Bartek → Anna: 6,33 PLN", output.ToString());
        Assert.Contains("Pominięte wydatki: 1; suma: 5,00 PLN", output.ToString());
        Assert.Contains("transactions 2026-12, potem assign", output.ToString());
        Assert.Equal(0, Run("assign", "3", "Bartek"));
        var export = directory.FilePath("export.json");
        Assert.Equal(0, Run("export", export));
        var data = new JsonStore().Load(export);
        Assert.Equal("Bartek", data.Transactions[2].Payer);
        Assert.Equal(0, new SettlementService(data).Settle(2026, 12).SkippedCount);
        Assert.Empty(error.ToString());
    }

    [Theory]
    [InlineData("assign", "1,2", "Anna", "Anna=0")]
    [InlineData("assign", "1,x", "Anna")]
    [InlineData("assign", "1,99", "Anna")]
    [InlineData("assign", "1", "Nieznany")]
    [InlineData("assign", "1")]
    [InlineData("settle", "2026-13")]
    [InlineData("transactions", "2026-1")]
    [InlineData("resident", "Anna=2")]
    public void InvalidHouseholdCommandsLeaveFileUntouched(params string[] command)
    {
        using var directory = new TestDirectory();
        var path = directory.FilePath("data.json");
        var data = new ExpenseData { Residents = ["Anna"] };
        data.Transactions.Add(new(new DateOnly(2026, 12, 1), -10m, "PLN", "Zakup"));
        new JsonStore().Save(path, data);
        var before = File.ReadAllText(path);
        using var output = new StringWriter();
        using var error = new StringWriter();
        Assert.Equal(1, Cli.Run(["--data", path, .. command], output, error));
        Assert.Contains("Błąd:", error.ToString());
        Assert.Equal(before, File.ReadAllText(path));
    }

    [Fact]
    public void MissingRateShowsClearErrorAndNoPartialBalances()
    {
        using var directory = new TestDirectory();
        var path = directory.FilePath("data.json");
        var data = new ExpenseData { Residents = ["Anna"] };
        data.Transactions.Add(new(new DateOnly(2026, 12, 1), -10m, "CHF", "Zakup"));
        new JsonStore().Save(path, data);
        using var output = new StringWriter();
        using var error = new StringWriter();
        Assert.Equal(1, Cli.Run(["--data", path, "settle", "2026-12"], output, error));
        Assert.Contains("Brak kursu waluty CHF", error.ToString());
        Assert.Empty(output.ToString());
    }
}
