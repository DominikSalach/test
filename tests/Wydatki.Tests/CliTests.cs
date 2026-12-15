namespace Wydatki.Tests;

public sealed class CliTests
{
    [Fact]
    public void MissingRateReturnsErrorWithoutStackTraceAndCanBeCorrected()
    {
        using var directory = new TestDirectory();
        var path = directory.FilePath("data.json");
        var csv = directory.Write("bank.csv", "data;kwota;waluta;opis\n2026-12-01;-10;CHF;Sklep");
        using var output = new StringWriter();
        using var error = new StringWriter();
        Assert.Equal(0, Cli.Run(["--data", path, "import", csv], output, error));
        var original = File.ReadAllText(path);
        output.GetStringBuilder().Clear();

        Assert.Equal(1, Cli.Run(["--data", path, "report", "2026-12"], output, error));

        Assert.Equal($"Błąd: Brak kursu waluty CHF. Ustaw go poleceniem rate.{Environment.NewLine}", error.ToString());
        Assert.Empty(output.ToString());
        Assert.Equal(original, File.ReadAllText(path));
        Assert.Equal(0, Cli.Run(["--data", path, "rate", "CHF", "4,75"], output, error));
        Assert.Equal(0, Cli.Run(["--data", path, "report", "2026-12"], output, error));
        Assert.Contains("Razem: 47,50 PLN", output.ToString());
    }

    [Theory]
    [InlineData("null")]
    [InlineData("{\"transactions\":null}")]
    [InlineData("{\"categories\":[]}")]
    [InlineData("{\"transactions\":[null]}")]
    [InlineData("{\"transactions\":[{\"currency\":null,\"description\":\"Sklep\"}]}")]
    [InlineData("{\"rules\":[null]}")]
    [InlineData("{\"exchangeRates\":{\"PLN\":2}}")]
    [InlineData("{\"exchangeRates\":{\"PLN\":1,\"EUR\":-1}}")]
    [InlineData("{\"budgets\":{\"Nieistniejąca\":10}}")]
    public void InvalidDataReturnsErrorWithoutStackTraceOrOverwritingFile(string json)
    {
        using var directory = new TestDirectory();
        var path = directory.Write("data.json", json);
        foreach (var command in new[] { new[] { "report", "2026-12" }, new[] { "category", "Jedzenie" } })
        {
            using var output = new StringWriter();
            using var error = new StringWriter();

            Assert.Equal(1, Cli.Run(["--data", path, .. command], output, error));

            Assert.StartsWith("Błąd: Plik danych", error.ToString());
            Assert.Single(error.ToString().Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries));
            Assert.Empty(output.ToString());
            Assert.Equal(json, File.ReadAllText(path));
        }
    }

    [Fact]
    public void CompleteWorkflowPersistsImportsShowsBudgetWarningAndExportsJson()
    {
        using var directory = new TestDirectory();
        var dataPath = directory.FilePath("data.json");
        var csvPath = directory.Write("bank.csv", "data;kwota;waluta;opis\n2026-12-15;-12,50;PLN;Biedronka\nzły wiersz");
        using var output = new StringWriter();
        using var error = new StringWriter();
        int Run(params string[] command) => Cli.Run(["--data", dataPath, .. command], output, error);

        Assert.Equal(0, Run("category", "Jedzenie"));
        Assert.Equal(0, Run("rule", "biedronka", "Jedzenie"));
        Assert.Equal(0, Run("budget", "Jedzenie", "10,00"));
        Assert.Equal(0, Run("rate", "EUR", "4,40"));
        Assert.Equal(0, Run("import", csvPath));
        Assert.Contains("Wiersz 3:", error.ToString());
        Assert.Equal(0, Run("import", csvPath));
        Assert.Equal(0, Run("report", "2026-12"));
        Assert.Contains("Pominięto", output.ToString());
        Assert.Contains("Jedzenie: 12,50 PLN / budżet 10,00 PLN", output.ToString());
        Assert.Contains("UWAGA: przekroczono budżet", output.ToString());
        Assert.Contains("Razem: 12,50 PLN", output.ToString());
        var exportPath = directory.FilePath("export.json");
        Assert.Equal(0, Run("export", exportPath));
        var exported = new JsonStore().Load(exportPath);
        Assert.Single(exported.Transactions);
        Assert.Single(exported.ImportedFiles);
        Assert.Equal(4.40m, exported.ExchangeRates["EUR"]);
        Assert.Equal(File.ReadAllText(dataPath), File.ReadAllText(exportPath));
    }

    [Theory]
    [InlineData("unknown")]
    [InlineData("import")]
    [InlineData("budget", "Jedzenie", "-1")]
    [InlineData("rate", "PLN", "2")]
    [InlineData("report", "2026-13")]
    [InlineData("report", "2026-1")]
    [InlineData("import", "missing.csv")]
    public void InvalidCommandReturnsErrorAndDoesNotCreateDataFile(params string[] command)
    {
        using var directory = new TestDirectory();
        var path = directory.FilePath("data.json");
        using var output = new StringWriter();
        using var error = new StringWriter();

        var exitCode = Cli.Run(["--data", path, .. command], output, error);

        Assert.Equal(1, exitCode);
        Assert.Contains("Błąd:", error.ToString());
        Assert.False(File.Exists(path));
    }

    [Fact]
    public void CorruptedDataIsReportedWithoutOverwritingIt()
    {
        using var directory = new TestDirectory();
        var path = directory.Write("data.json", "{broken");
        using var output = new StringWriter();
        using var error = new StringWriter();

        Assert.Equal(1, Cli.Run(["--data", path, "category", "Jedzenie"], output, error));
        Assert.Contains("Błąd:", error.ToString());
        Assert.Equal("{broken", File.ReadAllText(path));
    }

    [Fact]
    public void NoArgumentsShowsHelp()
    {
        using var output = new StringWriter();
        using var error = new StringWriter();

        Assert.Equal(0, Cli.Run([], output, error));
        Assert.Contains("Użycie:", output.ToString());
        Assert.Empty(error.ToString());
    }
}
