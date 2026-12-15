using System.Globalization;
using System.Text.Json;

namespace Wydatki;

public static class Cli
{
    private static readonly CultureInfo Polish = CultureInfo.GetCultureInfo("pl-PL");

    public static int Run(string[] args, TextWriter output, TextWriter error)
    {
        try
        {
            var path = "wydatki.json";
            if (args.Length > 0 && args[0] == "--data")
            {
                if (args.Length < 3)
                {
                    throw new ArgumentException("Po --data podaj ścieżkę pliku JSON i polecenie.");
                }

                path = args[1];
                args = args[2..];
            }

            if (args.Length == 0 || args[0] is "help" or "--help" or "-h")
            {
                output.WriteLine("""
                    Wydatki — domowe wydatki w JSON
                    Użycie: wydatki [--data plik.json] polecenie
                    import plik.csv                  Import CSV (data,kwota,waluta,opis)
                    category nazwa                   Dodaj kategorię
                    rule fragment-opisu kategoria    Dodaj regułę (pierwsza pasująca wygrywa)
                    budget kategoria kwota           Ustaw miesięczny budżet w PLN
                    rate waluta kurs                 Ustaw stały kurs: PLN za jednostkę waluty
                    report yyyy-MM                   Raport i ostrzeżenia budżetowe
                    export plik.json                 Eksport wszystkich danych i konfiguracji
                    Nazwy ze spacjami ujmuj w cudzysłowy. Ujemne kwoty są wydatkami.
                    """);
                return 0;
            }

            var expectedLength = args[0] switch
            {
                "import" or "category" or "report" or "export" => 2,
                "rule" or "budget" or "rate" => 3,
                _ => throw new ArgumentException("Nieznane polecenie. Użyj help.")
            };
            if (args.Length != expectedLength)
            {
                throw new ArgumentException("Nieprawidłowa liczba argumentów. Użyj help.");
            }

            var store = new JsonStore();
            var data = store.Load(path);
            var service = new ExpenseService(data);
            switch (args[0])
            {
                case "import":
                    var result = new CsvImporter().Import(args[1], data);
                    if (!result.AlreadyImported)
                    {
                        store.Save(path, data);
                    }

                    output.WriteLine(result.AlreadyImported ? "Pominięto: identyczny plik był już importowany."
                        : $"Zaimportowano: {result.ImportedCount}. Błędne wiersze: {result.Errors.Count}.");
                    foreach (var importError in result.Errors)
                    {
                        error.WriteLine($"Wiersz {importError.LineNumber}: {importError.Message}");
                    }

                    break;
                case "category":
                    service.AddCategory(args[1]);
                    store.Save(path, data);
                    output.WriteLine("Zapisano kategorię.");
                    break;
                case "rule":
                    service.AddRule(args[1], args[2]);
                    store.Save(path, data);
                    output.WriteLine("Zapisano regułę.");
                    break;
                case "budget":
                    service.SetBudget(args[1], ExpenseService.ParseAmount(args[2]));
                    store.Save(path, data);
                    output.WriteLine("Zapisano budżet miesięczny w PLN.");
                    break;
                case "rate":
                    service.SetRate(args[1], ExpenseService.ParseAmount(args[2]));
                    store.Save(path, data);
                    output.WriteLine("Zapisano kurs.");
                    break;
                case "report":
                    if (!DateOnly.TryParseExact(args[1] + "-01", "yyyy-MM-dd", CultureInfo.InvariantCulture,
                        DateTimeStyles.None, out var month))
                    {
                        throw new FormatException("Miesiąc musi mieć format yyyy-MM.");
                    }

                    var totals = service.Report(month.Year, month.Month);
                    output.WriteLine($"Wydatki za {args[1]} (PLN):");
                    foreach (var total in totals)
                    {
                        output.WriteLine($"{total.Category}: {Money(total.Amount)} PLN" +
                            (total.Budget.HasValue ? $" / budżet {Money(total.Budget.Value)} PLN" : ""));
                        if (total.IsOverBudget)
                        {
                            output.WriteLine($"UWAGA: przekroczono budżet kategorii {total.Category} o {Money(total.Amount - total.Budget!.Value)} PLN!");
                        }
                    }

                    output.WriteLine($"Razem: {Money(totals.Sum(total => total.Amount))} PLN");
                    break;
                case "export":
                    store.Save(args[1], data);
                    output.WriteLine("Wyeksportowano dane do JSON.");
                    break;
            }

            return 0;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or
            InvalidDataException or JsonException or ArgumentException or FormatException or OverflowException)
        {
            error.WriteLine($"Błąd: {exception.Message}");
            return 1;
        }
    }

    private static string Money(decimal amount) => amount.ToString("F2", Polish);
}
