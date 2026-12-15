using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Microsoft.VisualBasic.FileIO;

namespace Wydatki;

public sealed class CsvImporter
{
    public ImportResult Import(string path, ExpenseData data)
    {
        var bytes = File.ReadAllBytes(path);
        var fingerprint = Convert.ToHexString(SHA256.HashData(bytes));
        if (data.ImportedFiles.Contains(fingerprint, StringComparer.Ordinal))
        {
            return new ImportResult(0, true, []);
        }

        string content;
        try
        {
            content = new UTF8Encoding(false, true).GetString(bytes);
            if (content.StartsWith('\uFEFF'))
            {
                content = content[1..];
            }
        }
        catch (DecoderFallbackException)
        {
            var encoding = CodePagesEncodingProvider.Instance.GetEncoding(1250,
                EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback)!;
            content = encoding.GetString(bytes);
        }

        using var reader = new StringReader(content);
        var header = reader.ReadLine() ?? throw new FormatException("Plik CSV jest pusty.");
        var delimiter = header.Contains(';') ? ";" : ",";
        string[] columns;
        try
        {
            columns = ParseFields(header, delimiter);
        }
        catch (MalformedLineException)
        {
            throw new FormatException("Wiersz 1: nieprawidłowy nagłówek CSV.");
        }

        string[] requiredColumns = ["data", "kwota", "waluta", "opis"];
        if (columns.Length != requiredColumns.Length ||
            !requiredColumns.All(required => columns.Count(column =>
                column.Equals(required, StringComparison.OrdinalIgnoreCase)) == 1))
        {
            throw new FormatException("Wiersz 1: wymagany nagłówek data,kwota,waluta,opis (lub separator ;).");
        }

        var dateIndex = Array.FindIndex(columns, column => column.Equals("data", StringComparison.OrdinalIgnoreCase));
        var amountIndex = Array.FindIndex(columns, column => column.Equals("kwota", StringComparison.OrdinalIgnoreCase));
        var currencyIndex = Array.FindIndex(columns, column => column.Equals("waluta", StringComparison.OrdinalIgnoreCase));
        var descriptionIndex = Array.FindIndex(columns, column => column.Equals("opis", StringComparison.OrdinalIgnoreCase));
        var transactions = new List<Transaction>();
        var errors = new List<ImportError>();
        var lineNumber = 1;
        while (reader.ReadLine() is { } line)
        {
            lineNumber++;
            if (string.IsNullOrWhiteSpace(line))
            {
                continue;
            }

            try
            {
                var fields = ParseFields(line, delimiter);
                if (fields.Length != columns.Length)
                {
                    throw new FormatException("Oczekiwano czterech pól.");
                }

                if (!DateOnly.TryParseExact(fields[dateIndex], ["yyyy-MM-dd", "dd.MM.yyyy"],
                    CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
                {
                    throw new FormatException("Nieprawidłowa data; użyj yyyy-MM-dd lub dd.MM.yyyy.");
                }

                var amount = ExpenseService.ParseAmount(fields[amountIndex]);
                var currency = fields[currencyIndex].ToUpperInvariant();
                if (!ExpenseService.IsCurrency(currency))
                {
                    throw new FormatException("Waluta musi być trzyliterowym kodem, np. PLN.");
                }

                if (string.IsNullOrWhiteSpace(fields[descriptionIndex]))
                {
                    throw new FormatException("Opis nie może być pusty.");
                }

                transactions.Add(new Transaction(date, amount, currency, fields[descriptionIndex]));
            }
            catch (Exception exception) when (exception is FormatException or MalformedLineException)
            {
                errors.Add(new ImportError(lineNumber, exception is MalformedLineException
                    ? "Nieprawidłowe cudzysłowy lub pola CSV." : exception.Message));
            }
        }

        data.Transactions.AddRange(transactions);
        data.ImportedFiles.Add(fingerprint);
        return new ImportResult(transactions.Count, false, errors);
    }

    private static string[] ParseFields(string line, string delimiter)
    {
        using var parser = new TextFieldParser(new StringReader(line))
        {
            TextFieldType = FieldType.Delimited,
            HasFieldsEnclosedInQuotes = true,
            TrimWhiteSpace = true,
            CommentTokens = []
        };
        parser.SetDelimiters(delimiter);
        return parser.ReadFields() ?? [];
    }
}
