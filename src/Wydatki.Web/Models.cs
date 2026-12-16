using System.Globalization;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace Wydatki.Web;

public sealed class ReportModel
{
    public string Month { get; set; } = DateTime.Today.ToString("yyyy-MM", CultureInfo.InvariantCulture);
    public IReadOnlyList<CategoryTotal> Totals { get; set; } = [];
    public IReadOnlyList<Transaction> Recurring { get; set; } = [];
}

public sealed class TransactionsModel
{
    public string Month { get; set; } = DateTime.Today.ToString("yyyy-MM", CultureInfo.InvariantCulture);
    public string? Category { get; set; }
    public IReadOnlyList<string> Categories { get; set; } = [];
    public IReadOnlyList<TransactionRow> Rows { get; set; } = [];
    public IReadOnlyList<string> Residents { get; set; } = [];
    public bool Unassigned { get; set; }
    public int[] Numbers { get; set; } = [];
    public string? Payer { get; set; }
    public string? Weights { get; set; }
}

public sealed record TransactionRow(Transaction Transaction, string Category, int Number = 0);

public sealed class SettlementModel
{
    public string Month { get; set; } = DateTime.Today.ToString("yyyy-MM", CultureInfo.InvariantCulture);
    public SettlementResult? Result { get; set; }
}

public sealed class ImportModel
{
    public IFormFile? File { get; set; }
    [BindNever]
    public ImportResult? Result { get; set; }
}

public sealed class SettingsModel
{
    public string Kind { get; set; } = "category";
    public string? Name { get; set; }
    public string? Contains { get; set; }
    public string? Category { get; set; }
    public string? Amount { get; set; }
    public string? Currency { get; set; }
    public RecurringFormModel Recurring { get; set; } = new();
    [BindNever]
    public ExpenseData Data { get; set; } = new();
}

public sealed class RecurringFormModel
{
    public string? Name { get; set; }
    public string? Amount { get; set; }
    public string? Currency { get; set; } = "PLN";
    public string? Category { get; set; }
    public string? Frequency { get; set; } = "monthly";
    public string? Start { get; set; }
}

public static class PolishFormat
{
    public static string Money(decimal amount) => amount.ToString("N2", CultureInfo.GetCultureInfo("pl-PL"))
        .Replace('\u00a0', ' ').Replace('\u202f', ' ');
}
