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
                    resident nazwa                   Dodaj domownika (bez ; i =)
                    residents                        Lista domowników
                    transactions yyyy-MM             Lista transakcji z numerami do przypisania
                    refund numer on|off              Oznacz lub odznacz dodatnią transakcję jako zwrot
                    assign 1,2 płatnik [podział]      Przypisz wydatki; np. "Anna=2;Bartek=1"
                    settle yyyy-MM                   Rozliczenie w PLN i minimalna lista przelewów
                    recurring-add nazwa kwota waluta kategoria monthly|yearly yyyy-MM-dd
                    recurring-list                   Lista wydatków cyklicznych z identyfikatorami
                    recurring-end id yyyy-MM-dd       Zakończ cykl (data włącznie)
                    forecast [yyyy-MM]               Prognoza samych cykli na miesiąc po wskazanym (domyślnie obecnym)
                    Bez podziału: wszyscy obecni domownicy po 1. Podział może też mieć postać "Anna;Bartek".
                    Nazwy ze spacjami ujmuj w cudzysłowy. Ujemne kwoty są wydatkami; dodatnie zwroty je pomniejszają.
                    """);
                return 0;
            }

            var expectedLength = args[0] switch
            {
                "import" or "category" or "report" or "export" or "resident" or "transactions" or "settle" => 2,
                "residents" or "recurring-list" => 1,
                "recurring-add" => 7,
                "recurring-end" => 3,
                "forecast" => args.Length == 2 ? 2 : 1,
                "assign" => args.Length == 4 ? 4 : 3,
                "rule" or "budget" or "rate" => 3,
                "refund" => 3,
                _ => throw new ArgumentException("Nieznane polecenie. Użyj help.")
            };
            if (args.Length != expectedLength)
            {
                throw new ArgumentException("Nieprawidłowa liczba argumentów. Użyj help.");
            }

            var store = new JsonStore();
            var data = store.Load(path);
            var service = new ExpenseService(data);
            var household = new SettlementService(data);
            var recurring = new RecurringExpenseService(data);
            switch (args[0])
            {
                case "refund":
                    if (!int.TryParse(args[1], out var refundNumber))
                        throw new ArgumentException("Nieprawidłowy numer transakcji.");
                    var refund = args[2] switch
                    {
                        "on" => true,
                        "off" => false,
                        _ => throw new ArgumentException("Oznaczenie zwrotu: on lub off.")
                    };
                    service.SetRefund(refundNumber, refund);
                    store.Save(path, data);
                    output.WriteLine(refund ? "Oznaczono zwrot." : "Odznaczono zwrot.");
                    break;
                case "recurring-add":
                    var added = recurring.Add(args[1], ExpenseService.ParseAmount(args[2]), args[3], args[4],
                        RecurringExpenseService.ParseFrequency(args[5]), RecurringExpenseService.ParseDate(args[6]));
                    store.Save(path, data);
                    output.WriteLine($"Zapisano wydatek cykliczny: {added.Id}");
                    break;
                case "recurring-list":
                    foreach (var expense in data.RecurringExpenses)
                        output.WriteLine($"{expense.Id}: {expense.Name}; {Money(expense.Amount)} {expense.Currency}; {expense.Category}; " +
                            $"{(expense.Frequency == Recurrence.Monthly ? "co miesiąc" : "co rok")}; od {expense.Start:yyyy-MM-dd}; " +
                            (expense.End.HasValue ? $"zakończenie {expense.End:yyyy-MM-dd}" : "aktywny"));
                    if (data.RecurringExpenses.Count == 0) output.WriteLine("Brak wydatków cyklicznych.");
                    break;
                case "recurring-end":
                    if (!Guid.TryParse(args[1], out var id)) throw new ArgumentException("Nieprawidłowy identyfikator wydatku.");
                    recurring.End(id, RecurringExpenseService.ParseDate(args[2]));
                    store.Save(path, data);
                    output.WriteLine("Zapisano zakończenie wydatku cyklicznego.");
                    break;
                case "forecast":
                    var forecastMonth = args.Length == 2 ? ParseMonth(args[1]) : DateOnly.FromDateTime(DateTime.Today);
                    var forecast = recurring.Forecast(forecastMonth);
                    output.WriteLine($"Prognoza — tylko wydatki cykliczne za {forecastMonth.AddMonths(1):yyyy-MM} (PLN):");
                    foreach (var total in forecast)
                        output.WriteLine($"{total.Category}: {Money(total.Amount)} PLN" +
                            (total.Budget.HasValue ? $" / budżet {Money(total.Budget.Value)} PLN" : "") +
                            (total.IsOverBudget ? " — UWAGA: przekroczono budżet!" : ""));
                    output.WriteLine($"Razem: {Money(forecast.Sum(total => total.Amount))} PLN");
                    break;
                case "resident":
                    household.AddResident(args[1]);
                    store.Save(path, data);
                    output.WriteLine("Zapisano domownika.");
                    break;
                case "residents":
                    foreach (var resident in data.Residents) output.WriteLine(resident);
                    if (data.Residents.Count == 0) output.WriteLine("Brak domowników. Użyj resident nazwa.");
                    break;
                case "assign":
                    var numbers = args[1].Split(',').Select(text => int.TryParse(text, out var number) ? number
                        : throw new ArgumentException("Numery transakcji: np. 1,2.")).ToArray();
                    household.Assign(numbers, args[2], args.Length == 4 ? args[3] : null);
                    store.Save(path, data);
                    output.WriteLine("Przypisano wydatki.");
                    break;
                case "transactions":
                    var listMonth = ParseMonth(args[1]);
                    foreach (var row in data.Transactions.Select((transaction, index) => (Transaction: transaction, Number: index + 1))
                        .Where(row => row.Transaction.Date.Year == listMonth.Year && row.Transaction.Date.Month == listMonth.Month))
                    {
                        var transaction = recurring.ForPresentation(row.Transaction);
                        output.WriteLine($"{row.Number}: " + (transaction.RecurringExpenseId.HasValue ? "Cykliczny (pokryty importem): " : "") +
                            $"{transaction.Date:yyyy-MM-dd} {transaction.Description} {(transaction.IsRefund ? "[Zwrot] " : "")}{Money(transaction.Amount)} {transaction.Currency}; płatnik: {transaction.Payer ?? "nieprzypisany"}; podział: " +
                            (transaction.Shares is { Count: > 0 } ? string.Join(";", transaction.Shares.Select(share => $"{share.Resident}={share.Weight}")) : "nieprzypisany"));
                    }
                    foreach (var transaction in recurring.PendingOccurrences(listMonth.Year, listMonth.Month))
                        output.WriteLine($"Cykliczny: {transaction.Date:yyyy-MM-dd} {transaction.Description} {Money(transaction.Amount)} {transaction.Currency}; {service.CategoryFor(transaction)}");
                    break;
                case "settle":
                    var settlementMonth = ParseMonth(args[1]);
                    var settlement = household.Settle(settlementMonth.Year, settlementMonth.Month);
                    output.WriteLine($"Rozliczenie za {args[1]} (PLN):");
                    if (settlement.SkippedCount > 0)
                        output.WriteLine($"UWAGA: Pominięte wydatki: {settlement.SkippedCount}; suma: {Money(settlement.SkippedAmount)} PLN. Uzupełnij: transactions {args[1]}, potem assign.");
                    foreach (var resident in settlement.Residents)
                        output.WriteLine($"{resident.Resident}: zapłacił {Money(resident.Paid)} PLN; powinien {Money(resident.Owed)} PLN; saldo {Money(resident.Balance)} PLN");
                    foreach (var transfer in settlement.Transfers)
                        output.WriteLine($"{transfer.From} → {transfer.To}: {Money(transfer.Amount)} PLN");
                    if (settlement.Transfers.Count == 0) output.WriteLine("Brak przelewów — przypisane wydatki są rozliczone.");
                    break;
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
                        var usage = new BudgetUsageAdapter(total);
                        output.WriteLine($"{total.Category}: {Money(total.Amount)} PLN" +
                            (total.Budget.HasValue ? $" / budżet {Money(total.Budget.Value)} PLN ({usage.Label})" : ""));
                        if (total.IsOverBudget)
                        {
                            output.WriteLine($"UWAGA: przekroczono budżet kategorii {total.Category} o {Money(total.Amount - total.Budget!.Value)} PLN!");
                        }
                    }

                    output.WriteLine($"Razem: {Money(totals.Sum(total => total.Amount))} PLN");
                    foreach (var transaction in service.Transactions(month.Year, month.Month).Where(transaction => transaction.RecurringExpenseId.HasValue))
                        output.WriteLine($"Cykliczny: {transaction.Date:yyyy-MM-dd} {transaction.Description} {Money(-transaction.Amount)} {transaction.Currency}; {service.CategoryFor(transaction)}");
                    break;
                case "export":
                    store.Save(args[1], data);
                    output.WriteLine("Wyeksportowano dane do JSON.");
                    break;
            }

            return 0;
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or UnauthorizedAccessException or
            JsonException or ArgumentException or FormatException or OverflowException)
        {
            error.WriteLine($"Błąd: {exception.Message}");
            return 1;
        }
    }

    private static string Money(decimal amount) => amount.ToString("F2", Polish);

    private static DateOnly ParseMonth(string text) => DateOnly.TryParseExact(text + "-01", "yyyy-MM-dd",
        CultureInfo.InvariantCulture, DateTimeStyles.None, out var month) ? month
        : throw new FormatException("Miesiąc musi mieć format yyyy-MM.");
}
