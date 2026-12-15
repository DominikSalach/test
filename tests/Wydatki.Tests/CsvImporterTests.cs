using System.Text;

namespace Wydatki.Tests;

public sealed class CsvImporterTests
{
    [Theory]
    [InlineData("utf8")]
    [InlineData("utf8-bom")]
    [InlineData("windows-1250")]
    public void ImportsPolishTextInSupportedEncodingsAndPersistsIt(string encodingName)
    {
        using var directory = new TestDirectory();
        const string description = "Żółć, pieczywo i Śląsk";
        var encoding = encodingName == "windows-1250"
            ? CodePagesEncodingProvider.Instance.GetEncoding(1250)!
            : new UTF8Encoding(encodingName == "utf8-bom", true);
        var path = directory.FilePath("bank.csv");
        File.WriteAllBytes(path, [.. encoding.GetPreamble(), .. encoding.GetBytes(
            $"data;kwota;waluta;opis\n2026-12-15;-1.234,56;PLN;{description}")]);
        var data = new ExpenseData();

        var result = new CsvImporter().Import(path, data);
        var store = new JsonStore();
        var dataPath = directory.FilePath("data.json");
        store.Save(dataPath, data);

        Assert.Equal(1, result.ImportedCount);
        Assert.Empty(result.Errors);
        Assert.Equal(-1234.56m, Assert.Single(data.Transactions).Amount);
        Assert.Equal(description, Assert.Single(store.Load(dataPath).Transactions).Description);
        Assert.Contains(description, File.ReadAllText(dataPath));
        Assert.True(new CsvImporter().Import(path, data).AlreadyImported);
    }

    [Theory]
    [InlineData("12,50", 12.50)]
    [InlineData("-12,50", -12.50)]
    [InlineData("-1 234,56", -1234.56)]
    [InlineData("-1.234,56", -1234.56)]
    public void ImportsSupportedAmounts(string amount, double expected)
    {
        using var directory = new TestDirectory();
        var data = new ExpenseData();

        var result = new CsvImporter().Import(directory.Write("bank.csv",
            $"data;kwota;waluta;opis\n2026-12-15;{amount};PLN;Sklep"), data);

        Assert.Empty(result.Errors);
        Assert.Equal((decimal)expected, Assert.Single(data.Transactions).Amount);
    }

    [Fact]
    public void ReportsMalformedThousandsGroupingAndContinuesImport()
    {
        using var directory = new TestDirectory();
        var data = new ExpenseData();
        var csv = "data;kwota;waluta;opis\n2026-12-15;-1.23,56;PLN;Zły\n2026-12-15;-1.234,56;PLN;Dobry";

        var result = new CsvImporter().Import(directory.Write("bank.csv", csv), data);

        Assert.Equal(2, Assert.Single(result.Errors).LineNumber);
        Assert.Contains("Nieprawidłowa kwota", result.Errors[0].Message);
        Assert.Equal(1, result.ImportedCount);
        Assert.Equal(-1234.56m, Assert.Single(data.Transactions).Amount);
    }

    [Theory]
    [InlineData("data;kwota;waluta;opis\n15.12.2026;-12,50;pln;Biedronka", "Biedronka")]
    [InlineData("data,kwota,waluta,opis\n2026-12-15,\"-12,50\",PLN,\"Sklep, pieczywo\"", "Sklep, pieczywo")]
    [InlineData("data;kwota;waluta;opis\n2026-12-15;-12,50;PLN;\"Sklep; pieczywo\"", "Sklep; pieczywo")]
    [InlineData("data,kwota,waluta,opis\n2026-12-15,-12.50,PLN,\"Sklep \"\"ABC\"\"\"", "Sklep \"ABC\"")]
    [InlineData("\uFEFF OPIS ; WALUTA ; KWOTA ; DATA \r\nBiedronka;PLN;-12,50;2026-12-15", "Biedronka")]
    public void ImportsSupportedCsvFormats(string csv, string description)
    {
        using var directory = new TestDirectory();
        var data = new ExpenseData();
        var result = new CsvImporter().Import(directory.Write("bank.csv", csv), data);

        Assert.Equal(1, result.ImportedCount);
        Assert.Empty(result.Errors);
        Assert.False(result.AlreadyImported);
        Assert.Equal(new Transaction(new DateOnly(2026, 12, 15), -12.50m, "PLN", description), Assert.Single(data.Transactions));
        Assert.Single(data.ImportedFiles);
    }

    [Fact]
    public void ReportsBadLinesAndContinuesAfterBrokenQuotes()
    {
        using var directory = new TestDirectory();
        var path = directory.Write("bank.csv", """
            data;kwota;waluta;opis
            2026-12-01;-10,00;PLN;Dobry

            zła-data;-20,00;PLN;Zły
            2026-12-02;abc;PLN;Zła kwota
            2026-12-03;-30,00;PLN;"Niedomknięty opis
            2026-12-04;-40,00;PLN;Dobry po błędzie
            2026-12-05;-50,00;PLN
            2026-12-06;-60,00;PLN;Za;dużo
            2026-12-07;-70,00;123;Zła waluta
            2026-12-08;-80,00;PLN;
            """);
        var data = new ExpenseData();

        var result = new CsvImporter().Import(path, data);

        Assert.Equal(2, result.ImportedCount);
        Assert.Equal(new[] { 4, 5, 6, 8, 9, 10, 11 }, result.Errors.Select(error => error.LineNumber));
        Assert.Equal(-40m, data.Transactions[1].Amount);
    }

    [Theory]
    [InlineData("")]
    [InlineData("data;kwota;waluta\n2026-12-01;-10;PLN")]
    [InlineData("data;kwota;opis;opis")]
    [InlineData("\"data;kwota;waluta;opis")]
    public void InvalidHeaderDoesNotChangeState(string csv)
    {
        using var directory = new TestDirectory();
        var data = new ExpenseData();
        data.Transactions.Add(new Transaction(new DateOnly(2026, 12, 1), -1m, "PLN", "Istniejący"));

        Assert.Throws<FormatException>(() => new CsvImporter().Import(directory.Write("bank.csv", csv), data));

        Assert.Single(data.Transactions);
        Assert.Empty(data.ImportedFiles);
    }

    [Fact]
    public void PreservesIdenticalTransactionsButSkipsIdenticalFileAcrossNamesAndRestarts()
    {
        using var directory = new TestDirectory();
        const string csv = "data;kwota;waluta;opis\n2026-12-01;-10;PLN;Sklep\n2026-12-01;-10;PLN;Sklep";
        var data = new ExpenseData();
        var importer = new CsvImporter();
        Assert.Equal(2, importer.Import(directory.Write("first.csv", csv), data).ImportedCount);
        var store = new JsonStore();
        store.Save(directory.FilePath("data.json"), data);
        data = store.Load(directory.FilePath("data.json"));

        var result = importer.Import(directory.Write("renamed.csv", csv), data);

        Assert.True(result.AlreadyImported);
        Assert.Equal(0, result.ImportedCount);
        Assert.Equal(2, data.Transactions.Count);
        Assert.Single(data.ImportedFiles);
    }

    [Fact]
    public void KeepsIdenticalTransactionsInDifferentFileContents()
    {
        using var directory = new TestDirectory();
        const string csv = "data;kwota;waluta;opis\n2026-12-01;-10;PLN;Sklep";
        var data = new ExpenseData();
        var importer = new CsvImporter();
        importer.Import(directory.Write("first.csv", csv), data);

        var result = importer.Import(directory.Write("overlap.csv", csv + "\n2026-12-02;-20;PLN;Inny sklep"), data);

        Assert.Equal(2, result.ImportedCount);
        Assert.Equal(3, data.Transactions.Count);
        Assert.Equal(data.Transactions[0], data.Transactions[1]);
        Assert.Equal(2, data.ImportedFiles.Count);
    }

    [Fact]
    public void RemembersPartiallySuccessfulFile()
    {
        using var directory = new TestDirectory();
        var path = directory.Write("bank.csv", "data;kwota;waluta;opis\n2026-12-01;-10;PLN;Sklep\nzły wiersz");
        var data = new ExpenseData();
        var importer = new CsvImporter();

        Assert.Single(importer.Import(path, data).Errors);
        Assert.True(importer.Import(path, data).AlreadyImported);
        Assert.Single(data.Transactions);
    }
}
