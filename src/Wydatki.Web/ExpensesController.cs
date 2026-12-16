using System.Globalization;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;

namespace Wydatki.Web;

public sealed class ExpensesController(ExpenseRepository repository) : Controller
{
    [HttpGet]
    public IActionResult Index(string? month)
    {
        var model = new ReportModel();
        model.Month = month ?? model.Month;
        if (TryMonth(model.Month, out var date))
        {
            TryData(() =>
            {
                var data = repository.Read();
                model.Totals = new ExpenseService(data).Report(date.Year, date.Month);
                model.Recurring = new ExpenseService(data).Transactions(date.Year, date.Month)
                    .Where(transaction => transaction.RecurringExpenseId.HasValue).ToList();
            });
        }

        return View(model);
    }

    [HttpGet]
    public IActionResult Transactions(string? month, string? category, bool unassigned = false)
    {
        var model = new TransactionsModel { Category = category, Unassigned = unassigned };
        model.Month = month ?? model.Month;
        LoadTransactions(model);
        return View(model);
    }

    private void LoadTransactions(TransactionsModel model)
    {
        TryData(() =>
        {
            var data = repository.Read();
            model.Categories = data.Categories;
            model.Residents = data.Residents;
            if (TryMonth(model.Month, out var date))
            {
                var service = new ExpenseService(data);
                var recurring = new RecurringExpenseService(data);
                model.Rows = data.Transactions.Select((transaction, index) =>
                        new TransactionRow(recurring.ForPresentation(transaction), service.CategoryFor(transaction), index + 1))
                    .Concat(recurring.PendingOccurrences(date.Year, date.Month)
                        .Select(transaction => new TransactionRow(transaction, service.CategoryFor(transaction))))
                    .Where(row => row.Transaction.Date.Year == date.Year && row.Transaction.Date.Month == date.Month &&
                        (string.IsNullOrWhiteSpace(model.Category) || row.Category.Equals(model.Category, StringComparison.OrdinalIgnoreCase)) &&
                        (!model.Unassigned || (row.Number > 0 && row.Transaction.IsExpense &&
                            (row.Transaction.Payer is null || row.Transaction.Shares is not { Count: > 0 }))))
                    .OrderByDescending(row => row.Transaction.Date).ToList();
            }
        });
    }

    [HttpGet]
    public IActionResult Forecast(string? month)
    {
        var model = new ReportModel();
        model.Month = month ?? model.Month;
        if (TryMonth(model.Month, out var date))
            TryData(() => model.Totals = new RecurringExpenseService(repository.Read()).Forecast(date));
        return View(model);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public IActionResult AddRecurring(SettingsModel model)
    {
        model.Kind = "recurring";
        var form = model.Recurring;
        Require(form.Name, "Recurring.Name", "Podaj nazwę wydatku.");
        Require(form.Category, "Recurring.Category", "Wybierz kategorię.");
        Require(form.Currency, "Recurring.Currency", "Podaj walutę.");
        if (ModelState.IsValid)
            TryData(() => repository.Update(data =>
            {
                new RecurringExpenseService(data).Add(form.Name!, ExpenseService.ParseAmount(form.Amount ?? ""),
                    form.Currency!, form.Category!, RecurringExpenseService.ParseFrequency(form.Frequency ?? ""),
                    RecurringExpenseService.ParseDate(form.Start ?? ""));
                return true;
            }));
        if (ModelState.IsValid) return RedirectToAction(nameof(Settings));
        TryData(() => model.Data = repository.Read());
        return View("Settings", model);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public IActionResult EndRecurring(Guid id, string? end)
    {
        if (ModelState.IsValid)
            TryData(() => repository.Update(data =>
            {
                new RecurringExpenseService(data).End(id, RecurringExpenseService.ParseDate(end ?? ""));
                return true;
            }));
        if (ModelState.IsValid) return RedirectToAction(nameof(Settings));
        var model = new SettingsModel { Kind = "recurring" };
        TryData(() => model.Data = repository.Read());
        return View("Settings", model);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public IActionResult Refund(int number, bool? refund, TransactionsModel model)
    {
        if (!refund.HasValue) ModelState.AddModelError("", "Wybierz oznaczenie zwrotu.");
        TryMonth(model.Month, out _);
        if (ModelState.IsValid)
        {
            TryData(() => repository.Update(data =>
            {
                new ExpenseService(data).SetRefund(number, refund!.Value);
                return true;
            }));
            if (ModelState.IsValid) return RedirectToAction(nameof(Transactions),
                new { month = model.Month, category = model.Category, unassigned = model.Unassigned });
        }
        LoadTransactions(model);
        return View("Transactions", model);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public IActionResult Assign(TransactionsModel model)
    {
        Require(model.Payer, nameof(model.Payer), "Wybierz płatnika.");
        TryMonth(model.Month, out _);
        if (ModelState.IsValid)
        {
            TryData(() => repository.Update(data =>
            {
                new SettlementService(data).Assign(model.Numbers, model.Payer!, model.Weights);
                return true;
            }));
            if (ModelState.IsValid) return RedirectToAction(nameof(Transactions),
                new { month = model.Month, category = model.Category, unassigned = model.Unassigned });
        }
        LoadTransactions(model);
        return View("Transactions", model);
    }

    [HttpGet]
    public IActionResult Settlement(string? month)
    {
        var model = new SettlementModel();
        model.Month = month ?? model.Month;
        if (TryMonth(model.Month, out var date))
            TryData(() => model.Result = new SettlementService(repository.Read()).Settle(date.Year, date.Month));
        return View(model);
    }

    [HttpGet]
    public IActionResult Import() => View(new ImportModel());

    [HttpPost]
    [ValidateAntiForgeryToken]
    [RequestSizeLimit(6 * 1024 * 1024)]
    [RequestFormLimits(MultipartBodyLengthLimit = 6 * 1024 * 1024)]
    public async Task<IActionResult> Import(ImportModel model)
    {
        if (model.File is null || model.File.Length == 0)
        {
            ModelState.AddModelError(nameof(model.File), "Wybierz niepusty plik CSV.");
        }
        else if (model.File.Length > 5 * 1024 * 1024)
        {
            ModelState.AddModelError(nameof(model.File), "Plik CSV może mieć najwyżej 5 MB.");
        }

        if (ModelState.IsValid)
        {
            try
            {
                using var buffer = new MemoryStream();
                await model.File!.CopyToAsync(buffer);
                model.Result = repository.Update(data => new CsvImporter().Import(buffer.ToArray(), data));
            }
            catch (Exception exception) when (IsDataError(exception))
            {
                ModelState.AddModelError(nameof(model.File), "Błąd importu: " + exception.Message);
            }
        }

        return View(model);
    }

    [HttpGet]
    public IActionResult Settings()
    {
        var model = new SettingsModel();
        TryData(() => model.Data = repository.Read());
        return View(model);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public IActionResult Settings(SettingsModel model)
    {
        switch (model.Kind)
        {
            case "category": Require(model.Name, nameof(model.Name), "Podaj nazwę kategorii."); break;
            case "resident": Require(model.Name, nameof(model.Name), "Podaj nazwę domownika."); break;
            case "rule":
                Require(model.Contains, nameof(model.Contains), "Podaj fragment opisu.");
                Require(model.Category, nameof(model.Category), "Wybierz kategorię.");
                break;
            case "budget": Require(model.Category, nameof(model.Category), "Wybierz kategorię."); break;
            case "rate": Require(model.Currency, nameof(model.Currency), "Podaj kod waluty."); break;
            default: ModelState.AddModelError(nameof(model.Kind), "Nieznany rodzaj ustawienia."); break;
        }

        decimal amount = 0;
        if (model.Kind is "budget" or "rate")
        {
            try
            {
                amount = ExpenseService.ParseAmount(model.Amount ?? "");
                if (model.Kind == "budget" && amount < 0)
                    ModelState.AddModelError(nameof(model.Amount), "Budżet nie może być ujemny.");
                if (model.Kind == "rate" && (amount <= 0 ||
                    (string.Equals(model.Currency?.Trim(), "PLN", StringComparison.OrdinalIgnoreCase) && amount != 1)))
                    ModelState.AddModelError(nameof(model.Amount), "Kurs musi być dodatni, a kurs PLN równy 1.");
            }
            catch (Exception exception) when (exception is FormatException or OverflowException)
            {
                ModelState.AddModelError(nameof(model.Amount), "Nieprawidłowa kwota; użyj np. 1 234,56.");
            }
        }

        if (model.Kind == "rate" && !ExpenseService.IsCurrency(model.Currency?.Trim()))
            ModelState.AddModelError(nameof(model.Currency), "Waluta musi być trzyliterowym kodem, np. EUR.");

        if (ModelState.IsValid)
        {
            TryData(() => repository.Update(data =>
            {
                var service = new ExpenseService(data);
                switch (model.Kind)
                {
                    case "category": service.AddCategory(model.Name!); break;
                    case "resident": new SettlementService(data).AddResident(model.Name!); break;
                    case "rule": service.AddRule(model.Contains!, model.Category!); break;
                    case "budget": service.SetBudget(model.Category!, amount); break;
                    case "rate": service.SetRate(model.Currency!, amount); break;
                }
                return true;
            }));
            if (ModelState.IsValid) return RedirectToAction(nameof(Settings));
        }

        TryData(() => model.Data = repository.Read());
        return View(model);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public IActionResult Delete(string kind, string? key)
    {
        if (string.IsNullOrWhiteSpace(key)) ModelState.AddModelError("", "Wybierz ustawienie do usunięcia.");
        if (ModelState.IsValid)
        {
            TryData(() => repository.Update(data =>
            {
                var service = new ExpenseService(data);
                switch (kind)
                {
                    case "category": service.RemoveCategory(key!); break;
                    case "rule":
                        if (!int.TryParse(key, out var index)) throw new ArgumentException("Nieprawidłowa reguła.");
                        service.RemoveRule(index);
                        break;
                    case "budget": service.RemoveBudget(key!); break;
                    case "rate": service.RemoveRate(key!); break;
                    default: throw new ArgumentException("Nieznany rodzaj ustawienia.");
                }
                return true;
            }));
        }

        if (ModelState.IsValid) return RedirectToAction(nameof(Settings));
        var model = new SettingsModel();
        TryData(() => model.Data = repository.Read());
        return View("Settings", model);
    }

    private bool TryMonth(string text, out DateOnly date)
    {
        if (DateOnly.TryParseExact(text + "-01", "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out date))
            return true;
        ModelState.AddModelError("Month", "Miesiąc musi mieć format RRRR-MM, np. 2026-12.");
        return false;
    }

    private void Require(string? value, string field, string message)
    {
        if (string.IsNullOrWhiteSpace(value)) ModelState.AddModelError(field, message);
    }

    private void TryData(Action action)
    {
        try { action(); }
        catch (Exception exception) when (IsDataError(exception))
        {
            ModelState.AddModelError("", "Błąd danych: " + exception.Message);
        }
    }

    private static bool IsDataError(Exception exception) => exception is IOException or InvalidDataException or UnauthorizedAccessException or
        JsonException or ArgumentException or InvalidOperationException or FormatException or OverflowException;
}
