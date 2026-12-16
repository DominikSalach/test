using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Configuration;
using Wydatki.Web;

namespace Wydatki.Tests;

public sealed class WebTests : IDisposable
{
    [Fact]
    public async Task ShortenedCycleHasNoLabelOrCategoryUntilEndDateIsExtendedAgain()
    {
        var data = new ExpenseData();
        var recurring = new RecurringExpenseService(data);
        var expense = recurring.Add("Netflix", 50m, "PLN", "Rozrywka", Recurrence.Monthly, new(2026, 12, 31));
        new ExpenseService(data).AddRule("Netflix", "Bank");
        new CsvImporter().Import(Encoding.UTF8.GetBytes("data;kwota;waluta;opis\n2027-01-20;-50;PLN;Netflix"), data);
        new JsonStore().Save(DataPath, data);
        Assert.Equal(HttpStatusCode.Found, (await Post("/EndRecurring", "/Settings", ("id", expense.Id.ToString()), ("end", "2027-01-30"))).StatusCode);
        var html = await Get("/Transactions?month=2027-01&category=Bank&unassigned=true");
        Assert.Contains("Netflix", html);
        Assert.DoesNotContain("recurring-label", html);
        var report = await Get("/?month=2027-01");
        Assert.Contains("Razem: 50,00 PLN", report);
        Assert.DoesNotContain("Wliczone wydatki cykliczne", report);
        Assert.NotNull(Assert.Single(new JsonStore().Load(DataPath).Transactions).RecurringExpenseId);
        Assert.Equal(HttpStatusCode.Found, (await Post("/EndRecurring", "/Settings", ("id", expense.Id.ToString()), ("end", "2027-01-31"))).StatusCode);
        Assert.Contains("recurring-label", await Get("/Transactions?month=2027-01&category=Rozrywka&unassigned=true"));
        Assert.Contains("Razem: 50,00 PLN", await Get("/?month=2027-01"));
    }

    [Fact]
    public async Task RecurringFormValuesAndErrorsDoNotLeakToOtherSettingsForms()
    {
        await AddSetting("category", ("Name", "Rozrywka"));
        var html = await Html(await Post("/AddRecurring", "/Settings", ("Name", "Netflix"), ("Amount", "abc"),
            ("Currency", "EUR"), ("Category", "Rozrywka"), ("Frequency", "yearly"), ("Start", "2026-12-31")));
        var recurringForm = Regex.Match(html, "<form[^>]*id=\"recurring-form\"[\\s\\S]*?</form>").Value;
        Assert.Contains("name=\"Recurring.Name\"", recurringForm);
        Assert.Contains("value=\"Netflix\"", recurringForm);
        Assert.Contains("value=\"EUR\"", recurringForm);
        Assert.Contains("value=\"abc\"", recurringForm);
        var categoryPanel = Regex.Match(html, "<section id=\"categories\"[\\s\\S]*?</section>").Value;
        var ratePanel = Regex.Match(html, "<section id=\"rates\"[\\s\\S]*?</section>").Value;
        Assert.DoesNotContain("value=\"Netflix\"", categoryPanel);
        var rateCurrency = Regex.Match(ratePanel, "<input[^>]*id=\"Currency\"[^>]*>").Value;
        Assert.NotEmpty(rateCurrency);
        Assert.DoesNotContain("value=\"EUR\"", rateCurrency);
        Assert.DoesNotContain("value=\"abc\"", Regex.Match(ratePanel, "<input[^>]*id=\"RateAmount\"[^>]*>").Value);
        html = await Html(await Post("/AddRecurring", "/Settings", ("Name", ""), ("Amount", "50"),
            ("Currency", "PLN"), ("Category", "Rozrywka"), ("Frequency", "monthly"), ("Start", "2026-12-31")));
        Assert.Contains("data-valmsg-for=\"Recurring.Name\"", html);
        categoryPanel = Regex.Match(html, "<section id=\"categories\"[\\s\\S]*?</section>").Value;
        Assert.DoesNotContain("Podaj nazwę wydatku", categoryPanel);
        Assert.Empty(new JsonStore().Load(DataPath).RecurringExpenses);
    }

    [Fact]
    public async Task UnassignedFilterIncludesOnlyAssignableStoredExpenses()
    {
        var data = new ExpenseData();
        var recurring = new RecurringExpenseService(data);
        recurring.Add("Netflix", 50m, "PLN", "Rozrywka", Recurrence.Monthly, new(2026, 12, 1));
        recurring.Add("Wirtualny", 30m, "PLN", "Dom", Recurrence.Monthly, new(2026, 12, 1));
        new CsvImporter().Import(Encoding.UTF8.GetBytes("data;kwota;waluta;opis\n2026-12-20;-50;PLN;Netflix"), data);
        data.Transactions.Add(new(new(2026, 12, 20), -10m, "PLN", "Zwykły"));
        data.Transactions.Add(new(new(2026, 12, 20), 100m, "PLN", "Wpływ"));
        new JsonStore().Save(DataPath, data);
        var all = await Get("/Transactions?month=2026-12");
        Assert.Contains("Wirtualny", all);
        var filtered = await Get("/Transactions?month=2026-12&unassigned=true");
        Assert.Contains("Netflix", filtered);
        Assert.Contains("Zwykły", filtered);
        Assert.DoesNotContain("Wirtualny", filtered);
        Assert.DoesNotContain("Wpływ", filtered);
        Assert.Contains("Wybierz transakcję 1", filtered);
        Assert.Contains("Wybierz transakcję 2", filtered);
    }

    [Fact]
    public async Task ImportedCycleAppearsOnceInReportAndTransactionsAndRemainsAssignable()
    {
        var data = new ExpenseData();
        new RecurringExpenseService(data).Add("Netflix", 50m, "PLN", "Rozrywka", Recurrence.Monthly, new(2026, 12, 31));
        new ExpenseService(data).SetBudget("Rozrywka", 50m);
        new SettlementService(data).AddResident("Anna");
        new JsonStore().Save(DataPath, data);
        Assert.Contains("Zaimportowano", await Upload(Encoding.UTF8.GetBytes("data;kwota;waluta;opis\n2026-12-20;-50;PLN;Netflix")));
        var report = await Get("/?month=2026-12");
        Assert.Contains("Razem: 50,00 PLN", report);
        Assert.Contains("Wliczone wydatki cykliczne", report);
        Assert.Contains("Netflix — 20.12.2026", report);
        Assert.DoesNotContain("Przekroczono budżet", report);
        var transactions = await Get("/Transactions?month=2026-12&category=Rozrywka");
        Assert.Single(Regex.Matches(transactions, "recurring-label"));
        Assert.Contains("20.12.2026", transactions);
        Assert.DoesNotContain("31.12.2026", transactions);
        Assert.Contains("pokryty importem", transactions);
        Assert.Contains("Wybierz transakcję 1", transactions);
        Assert.Contains("Razem: 50,00 PLN", await Get("/Forecast?month=2026-11"));
        Assert.Equal(HttpStatusCode.Found, (await PostAssignments([1], "Anna")).StatusCode);
        Assert.DoesNotContain("recurring-label", await Get("/Transactions?month=2026-12&unassigned=true"));
        Assert.Equal(50m, Assert.Single(new SettlementService(new JsonStore().Load(DataPath)).Settle(2026, 12).Residents).Paid);
        Assert.Contains("Razem: 50,00 PLN", await Get("/?month=2026-12"));
    }

    [Fact]
    public async Task RecurringSettingsReportTransactionsForecastAndEndWorkThroughHttp()
    {
        await AddSetting("category", ("Name", "Rozrywka"));
        await AddSetting("budget", ("Category", "Rozrywka"), ("Amount", "40"));
        var added = await Post("/AddRecurring", "/Settings", ("Name", "Netflix"), ("Amount", "50"),
            ("Currency", "PLN"), ("Category", "Rozrywka"), ("Frequency", "monthly"), ("Start", "2026-12-31"));
        Assert.Equal(HttpStatusCode.Found, added.StatusCode);
        var expense = Assert.Single(new JsonStore().Load(DataPath).RecurringExpenses);
        var settings = await Get("/Settings");
        Assert.Contains("Netflix", settings);
        Assert.Contains("co miesiąc", settings);
        var report = await Get("/?month=2026-12");
        Assert.Contains("Razem: 50,00 PLN", report);
        Assert.Contains("Wliczone wydatki cykliczne", report);
        Assert.Contains("Netflix", report);
        var transactions = await Get("/Transactions?month=2027-02&category=Rozrywka");
        Assert.Contains("28.02.2027", transactions);
        Assert.Contains("recurring-label\">Cykliczny", transactions);
        Assert.DoesNotContain("type=\"checkbox\" name=\"Numbers\"", transactions);
        Assert.DoesNotContain("Netflix", await Get("/Transactions?month=2027-02&unassigned=true"));
        var forecast = await Get("/Forecast?month=2026-12");
        Assert.Contains("za 2027-01", forecast);
        Assert.Contains("Razem: 50,00 PLN", forecast);
        Assert.Contains("Przekroczono budżet", forecast);
        var ended = await Post("/EndRecurring", "/Settings", ("id", expense.Id.ToString()), ("end", "2026-12-31"));
        Assert.Equal(HttpStatusCode.Found, ended.StatusCode);
        Assert.Contains("zakończenie 2026-12-31", await Get("/Settings"));
        Assert.Contains("Razem: 0,00 PLN", await Get("/Forecast?month=2026-12"));
        Assert.Contains("Razem: 50,00 PLN", await Get("/?month=2026-12"));
        Assert.Empty(new JsonStore().Load(DataPath).Transactions);
    }

    [Fact]
    public async Task RecurringYearlyCycleOnlyAppearsInAnniversaryMonth()
    {
        var response = await Post("/AddRecurring", "/Settings", ("Name", "Polisa"), ("Amount", "600"),
            ("Currency", "PLN"), ("Category", ExpenseData.Uncategorized), ("Frequency", "yearly"), ("Start", "2026-12-20"));
        Assert.Equal(HttpStatusCode.Found, response.StatusCode);
        Assert.Contains("co rok", await Get("/Settings"));
        Assert.Contains("Razem: 600,00 PLN", await Get("/?month=2027-12"));
        Assert.Contains("Razem: 0,00 PLN", await Get("/?month=2027-01"));
    }

    [Theory]
    [InlineData("0", "monthly", "2026-12-01", "Kwota wydatku musi być dodatnia")]
    [InlineData("abc", "monthly", "2026-12-01", "Nieprawidłowa kwota")]
    [InlineData("10", "weekly", "2026-12-01", "Cykl musi mieć wartość")]
    [InlineData("10", "monthly", "2026-02-30", "Data musi mieć format")]
    public async Task RecurringInvalidInputShowsErrorWithoutSaving(string amount, string frequency, string start, string message)
    {
        var response = await Post("/AddRecurring", "/Settings", ("Name", "Test"), ("Amount", amount),
            ("Currency", "PLN"), ("Category", ExpenseData.Uncategorized), ("Frequency", frequency), ("Start", start));
        Assert.Contains(message, await Html(response));
        Assert.False(File.Exists(DataPath));
    }

    [Fact]
    public async Task RecurringEndValidationMissingRatesAndCsrfProduceControlledErrors()
    {
        var data = new ExpenseData();
        var expense = new RecurringExpenseService(data).Add("Rachunek", 10m, "CHF", "Dom", Recurrence.Monthly, new(2026, 12, 1));
        new JsonStore().Save(DataPath, data);
        var before = File.ReadAllText(DataPath);
        Assert.Contains("Brak kursu waluty CHF", await Get("/?month=2026-12"));
        Assert.Contains("Brak kursu waluty CHF", await Get("/Forecast?month=2026-12"));
        Assert.Contains("Miesiąc musi mieć format", await Get("/Forecast?month=bad"));
        Assert.Contains("nie może być wcześniejsza", await Html(await Post("/EndRecurring", "/Settings",
            ("id", expense.Id.ToString()), ("end", "2026-11-30"))));
        Assert.Contains("nie istnieje", await Html(await Post("/EndRecurring", "/Settings",
            ("id", Guid.NewGuid().ToString()), ("end", "2026-12-01"))));
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsync("/AddRecurring", new FormUrlEncodedContent([]))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsync("/EndRecurring", new FormUrlEncodedContent([]))).StatusCode);
        Assert.Equal(before, File.ReadAllText(DataPath));
    }

    [Fact]
    public async Task ReportWithTinyBudgetShowsActualPercentageAndFullRedBarWithoutOverflow()
    {
        var data = new ExpenseData();
        new ExpenseService(data).SetBudget(ExpenseData.Uncategorized, 0.0000000000000000000000000001m);
        data.Transactions.Add(new(new DateOnly(2026, 12, 1), -1m, "PLN", "Zakup"));
        new JsonStore().Save(DataPath, data);

        var html = await Get("/?month=2026-12");

        Assert.Contains("<span>1000000000000000000000000000000%</span>", html);
        Assert.Contains("aria-valuetext=\"1000000000000000000000000000000%\"", html);
        Assert.Contains("budget-fill red\" style=\"width: 100%", html);
        Assert.Contains("Budżety przekroczone: 1 z 1", html);
        Assert.Contains("Razem: 1,00 PLN", html);
    }

    [Theory]
    [InlineData("ALLEGRO ZWROT")]
    [InlineData("ALLEGRO zwrotu")]
    [InlineData("ALLEGRO ZWROTY")]
    public async Task RefundsReduceWebReportBudgetAndSettlementAndAppearInUnassignedFilter(string description)
    {
        var data = new ExpenseData { Residents = ["Anna", "Bartek"] };
        var service = new ExpenseService(data);
        service.AddRule("ALLEGRO", "Zakupy");
        service.SetBudget("Zakupy", 80m);
        data.Transactions.AddRange([
            new(new(2026, 12, 1), -100m, "PLN", "ALLEGRO zakup"),
            new(new(2026, 12, 2), 40m, "PLN", description),
            new(new(2026, 12, 3), 1000m, "PLN", "Pensja")
        ]);
        new JsonStore().Save(DataPath, data);
        var report = await Get("/?month=2026-12");
        Assert.Contains("Razem: 60,00 PLN", report);
        Assert.Contains("aria-valuetext=\"75%\"", report);
        Assert.Matches("budget-fill green\" style=\"width: 75(?:\\.0+)?%", report);
        Assert.Contains("Budżety przekroczone: 0 z 1", report);
        var transactions = await Get("/Transactions?month=2026-12");
        Assert.Contains("<strong>Zwrot</strong>", transactions);
        Assert.Contains("form=\"refund-2\">Odznacz zwrot", transactions);
        Assert.Contains("name=\"Numbers\" value=\"2\"", transactions);
        Assert.DoesNotContain("name=\"Numbers\" value=\"3\"", transactions);
        var unassigned = await Get("/Transactions?month=2026-12&unassigned=true&category=Zakupy");
        Assert.Contains(description, unassigned);
        Assert.DoesNotContain("Pensja", unassigned);
        Assert.Equal(HttpStatusCode.Found, (await PostAssignments([1, 2], "Anna")).StatusCode);
        var settlement = await Get("/Settlement?month=2026-12");
        Assert.Contains("Bartek → Anna: 30,00 PLN", settlement);
        Assert.DoesNotContain("Pominięte wydatki:", settlement);
        Assert.DoesNotContain(description, await Get("/Transactions?month=2026-12&unassigned=true"));
    }

    [Fact]
    public async Task WebManualRefundOverridesPersistAndPreserveFiltersAndAssignment()
    {
        var data = new ExpenseData { Residents = ["Anna"] };
        new ExpenseService(data).AddRule("ALLEGRO", "Zakupy");
        data.Transactions.AddRange([
            new(new(2026, 12, 1), 10m, "PLN", "ALLEGRO ZWROT"),
            new(new(2026, 12, 2), 20m, "PLN", "ALLEGRO korekta")
        ]);
        new JsonStore().Save(DataPath, data);
        Assert.Equal(HttpStatusCode.Found, (await PostAssignments([1], "Anna")).StatusCode);
        var response = await Post("/Refund", "/Transactions?month=2026-12", ("number", "1"),
            ("refund", "false"), ("Month", "2026-12"), ("Category", "Zakupy"), ("Unassigned", "true"));
        Assert.Equal(HttpStatusCode.Found, response.StatusCode);
        Assert.Contains("month=2026-12", response.Headers.Location!.OriginalString);
        Assert.Contains("category=Zakupy", response.Headers.Location.OriginalString);
        Assert.Contains("unassigned=True", response.Headers.Location.OriginalString);
        data = new JsonStore().Load(DataPath);
        Assert.False(data.Transactions[0].IsRefund);
        Assert.Equal("Anna", data.Transactions[0].Payer);
        var transactions = await Get("/Transactions?month=2026-12");
        Assert.DoesNotContain("<strong>Zwrot</strong>", transactions);
        Assert.Contains("form=\"refund-1\">Oznacz zwrot", transactions);
        Assert.Equal(HttpStatusCode.Found, (await Post("/Refund", "/Transactions?month=2026-12",
            ("number", "2"), ("refund", "true"), ("Month", "2026-12"))).StatusCode);
        Assert.True(new JsonStore().Load(DataPath).Transactions[1].IsRefund);
        Assert.Contains("Razem: -20,00 PLN", await Get("/?month=2026-12"));
        Assert.Contains("ALLEGRO korekta", await Get("/Transactions?month=2026-12&unassigned=true"));
    }

    [Theory]
    [InlineData("99", "true", "2026-12")]
    [InlineData("1", "true", "2026-12")]
    [InlineData("2", "true", "2026-12")]
    [InlineData("3", "invalid", "2026-12")]
    [InlineData("3", "", "2026-12")]
    [InlineData("3", "true", "bad")]
    public async Task InvalidWebRefundOverrideShowsValidationWithoutSaving(string number, string refund, string month)
    {
        var data = new ExpenseData();
        data.Transactions.AddRange([
            new(new(2026, 12, 1), -10m, "PLN", "Zakup"),
            new(new(2026, 12, 2), 0m, "PLN", "Zero"),
            new(new(2026, 12, 3), 10m, "PLN", "ZWROT")
        ]);
        new JsonStore().Save(DataPath, data);
        var before = File.ReadAllText(DataPath);
        var html = await Html(await Post("/Refund", "/Transactions?month=2026-12",
            ("number", number), ("refund", refund), ("Month", month)));
        Assert.Contains("validation-summary-errors", html);
        Assert.Equal(before, File.ReadAllText(DataPath));
    }

    [Fact]
    public async Task RefundOverrideRequiresAntiforgeryToken()
    {
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsync("/Refund",
            new FormUrlEncodedContent(new Dictionary<string, string>
                { ["number"] = "1", ["refund"] = "true", ["Month"] = "2026-12" }))).StatusCode);
    }

    private readonly TestDirectory directory = new();
    private readonly WebApplicationFactory<Program> factory;
    private readonly HttpClient client;
    private string DataPath => directory.FilePath("data.json");

    public WebTests()
    {
        factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<ExpenseRepository>();
                services.AddSingleton(new ExpenseRepository(DataPath));
            }));
        client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
    }

    [Fact]
    public async Task ReportShowsMonthPolishAmountsBudgetsWarningAndTotal()
    {
        Seed();
        var html = await Get("/?month=2026-12");

        Assert.Contains("lang=\"pl\"", html);
        Assert.Contains("1 234,56", html);
        Assert.Contains("1 000,00", html);
        Assert.Contains("over-budget", html);
        Assert.Contains("Przekroczono budżet", html);
        Assert.Contains("Razem: 1 254,56 PLN", html);
        Assert.Contains("Oszczędności", html);
        Assert.Equal(2, Regex.Matches(html, "role=\"progressbar\"").Count);
        Assert.Contains("budget-fill red\" style=\"width: 100%", html);
        Assert.Contains("123%", html);
        Assert.Contains("budget-fill green\" style=\"width: 0%", html);
        Assert.Contains("Budżety przekroczone: 1 z 2", html);
        Assert.DoesNotContain("9 999,00", html);
        Assert.Contains("site.css", html);
        Assert.DoesNotContain("https://", html);
        Assert.DoesNotContain("<script", html);
        var css = await client.GetAsync("/site.css");
        Assert.Equal(HttpStatusCode.OK, css.StatusCode);
        Assert.Contains("#9d1515", await css.Content.ReadAsStringAsync());
    }

    [Theory]
    [InlineData("79.5", "100", "green", "79.5", "80%", 0)]
    [InlineData("80", "100", "yellow", "80", "80%", 0)]
    [InlineData("83", "100", "yellow", "83", "83%", 0)]
    [InlineData("100", "100", "yellow", "100", "100%", 0)]
    [InlineData("124", "100", "red", "100", "124%", 1)]
    [InlineData("0", "0", "green", "0", "— (budżet 0 PLN)", 0)]
    [InlineData("1", "0", "red", "100", "— (budżet 0 PLN)", 1)]
    public async Task ReportRendersBudgetUsageWithInvariantWidthAndActualLabel(string amount, string budget,
        string color, string width, string label, int exceeded)
    {
        var data = new ExpenseData();
        new ExpenseService(data).SetBudget(ExpenseData.Uncategorized, ExpenseService.ParseAmount(budget));
        data.Transactions.Add(new(new DateOnly(2026, 12, 1), -ExpenseService.ParseAmount(amount), "PLN", "Zakup"));
        new JsonStore().Save(DataPath, data);

        var html = await Get("/?month=2026-12");

        var fill = Regex.Match(html, $"budget-fill {color}\" style=\"width: ([0-9.]+)%");
        Assert.True(fill.Success, "Brak paska o oczekiwanym kolorze i szerokości zapisanej niezależnie od kultury.");
        Assert.Equal(ExpenseService.ParseAmount(width), ExpenseService.ParseAmount(fill.Groups[1].Value));
        Assert.Contains($"aria-valuetext=\"{label}\"", html);
        Assert.Contains($"<span>{label}</span>", html);
        Assert.Contains($"Budżety przekroczone: {exceeded} z 1", html);
    }

    [Fact]
    public async Task ReportWithoutBudgetsShowsNoBarsAndZeroSummary()
    {
        var data = new ExpenseData();
        data.Transactions.Add(new(new DateOnly(2026, 12, 1), -10m, "PLN", "Zakup"));
        new JsonStore().Save(DataPath, data);

        var html = await Get("/?month=2026-12");

        Assert.DoesNotContain("role=\"progressbar\"", html);
        Assert.Contains("Budżety przekroczone: 0 z 0", html);
    }

    [Fact]
    public async Task EmptyReportShowsZeroAndNextMonthDoesNotShowOldExpenses()
    {
        var empty = await Get("/?month=2026-12");
        Assert.Contains("Razem: 0,00 PLN", empty);
        Assert.Contains("Budżety przekroczone: 0 z 0", empty);
        Seed();
        Assert.Contains("Razem: 0,00 PLN", await Get("/?month=2027-01"));
    }

    [Fact]
    public async Task MissingRateShowsMessageAndSettingsLinkWithoutPartialTotal()
    {
        var data = new ExpenseData();
        data.Transactions.Add(new(new DateOnly(2026, 12, 1), -10, "CHF", "Sklep"));
        new JsonStore().Save(DataPath, data);

        var html = await Get("/?month=2026-12");

        Assert.Contains("Brak kursu waluty CHF", html);
        Assert.Contains("href=\"/Settings#rates\"", html);
        Assert.DoesNotContain("Razem:", html);
        await AddSetting("rate", ("Currency", "CHF"), ("Amount", "4,75"));
        Assert.Contains("Razem: 47,50 PLN", await Get("/?month=2026-12"));
    }

    [Theory]
    [InlineData("/?month=2026-13")]
    [InlineData("/?month=abc")]
    [InlineData("/Transactions?month=2026-1")]
    public async Task InvalidMonthShowsFieldError(string path)
    {
        var html = await Get(path);
        Assert.Contains("Miesiąc musi mieć format", html);
        Assert.Contains("field-validation-error", html);
    }

    [Fact]
    public async Task ImportShowsCountLineNumberReasonAndDuplicateAcrossCliRestart()
    {
        const string csv = "data;kwota;waluta;opis\n2026-12-01;-12,50;PLN;Sklep\n2026-12-02;abc;PLN;Błąd";
        var html = await Upload(Encoding.UTF8.GetBytes(csv));

        Assert.Contains("Zaimportowano: 1. Błędne wiersze: 1.", html);
        Assert.Contains("<td>3</td>", html);
        Assert.Contains("Nieprawidłowa kwota", html);
        Assert.Single(new JsonStore().Load(DataPath).Transactions);
        Assert.Contains("plik był już importowany", await Upload(Encoding.UTF8.GetBytes(csv), "renamed.csv"));
        using var output = new StringWriter();
        using var error = new StringWriter();
        Assert.Equal(0, Cli.Run(["--data", DataPath, "import", directory.Write("cli.csv", csv)], output, error));
        Assert.Contains("Pominięto", output.ToString());
        Assert.Single(new JsonStore().Load(DataPath).Transactions);
        Assert.Contains("-12,50", await Get("/Transactions?month=2026-12"));
    }

    [Theory]
    [InlineData("zły nagłówek", "nagłówek")]
    [InlineData("", "niepusty plik CSV")]
    public async Task BadUploadShowsFileErrorAndDoesNotSave(string csv, string message)
    {
        var html = await Upload(Encoding.UTF8.GetBytes(csv));
        Assert.Contains(message, html);
        Assert.Contains("data-valmsg-for=\"File\"", html);
        Assert.Contains("field-validation-error", html);
        Assert.False(File.Exists(DataPath));
    }

    [Fact]
    public async Task MissingFileShowsFieldError()
    {
        using var body = new MultipartFormDataContent();
        body.Add(new StringContent(await Token("/Import")), "__RequestVerificationToken");
        var html = await Html(await client.PostAsync("/Import", body));
        Assert.Contains("Wybierz niepusty plik CSV", html);
        Assert.False(File.Exists(DataPath));
    }

    [Fact]
    public async Task InvalidEncodingAndOversizeUploadsShowFieldErrors()
    {
        Assert.Contains("Błąd importu", await Upload([0xff, 0xff]));
        Assert.Contains("najwyżej 5 MB", await Upload(new byte[5 * 1024 * 1024 + 1]));
        Assert.False(File.Exists(DataPath));
    }

    [Fact]
    public async Task TransactionsFilterByMonthAndCategoryAndEscapeDescription()
    {
        Seed();
        var html = await Get("/Transactions?month=2026-12&category=Jedzenie");
        Assert.Contains("Biedronka", html);
        Assert.Contains("-1 234,56", html);
        Assert.DoesNotContain("Bilet", html);
        Assert.DoesNotContain("Stary zakup", html);
        Assert.Contains("Brak transakcji", await Get("/Transactions?month=2026-12&category=Nieistniejąca"));
        var data = new JsonStore().Load(DataPath);
        data.Transactions.Add(new(new DateOnly(2026, 12, 1), 10, "PLN", "<script>alert(1)</script>"));
        new JsonStore().Save(DataPath, data);
        var raw = await (await client.GetAsync("/Transactions?month=2026-12")).Content.ReadAsStringAsync();
        Assert.Contains("&lt;script&gt;", raw);
        Assert.DoesNotContain("<script>", raw);
        Assert.Contains("10,00", WebUtility.HtmlDecode(raw));
    }

    [Fact]
    public async Task SettingsAddAndDeleteEveryKindAndShareDataWithCli()
    {
        await AddSetting("category", ("Name", "Jedzenie"));
        await AddSetting("rule", ("Contains", "sklep"), ("Category", "Jedzenie"));
        await AddSetting("budget", ("Category", "Jedzenie"), ("Amount", "1 234,56"));
        await AddSetting("rate", ("Currency", "CHF"), ("Amount", "4,75"));
        var html = await Get("/Settings");
        Assert.Contains("sklep → Jedzenie", html);
        Assert.Contains("Jedzenie: 1 234,56 PLN", html);
        Assert.Contains("CHF: 4,75 PLN", html);
        var data = new JsonStore().Load(DataPath);
        Assert.Equal(1234.56m, data.Budgets["Jedzenie"]);
        Assert.Equal(4.75m, data.ExchangeRates["CHF"]);
        using var output = new StringWriter();
        using var error = new StringWriter();
        Assert.Equal(0, Cli.Run(["--data", DataPath, "category", "Transport"], output, error));
        Assert.Contains("Transport", await Get("/Settings"));

        await Delete("rule", "0");
        await Delete("budget", "Jedzenie");
        await Delete("rate", "CHF");
        await Delete("category", "Jedzenie");
        data = new JsonStore().Load(DataPath);
        Assert.Empty(data.Rules);
        Assert.Empty(data.Budgets);
        Assert.False(data.ExchangeRates.ContainsKey("CHF"));
        Assert.DoesNotContain("Jedzenie", data.Categories);
        Assert.Contains("Transport", data.Categories);
    }

    [Theory]
    [InlineData("budget", "abc", "Nieprawidłowa kwota")]
    [InlineData("budget", "-1", "Budżet nie może być ujemny")]
    [InlineData("rate", "0", "Kurs musi być dodatni")]
    [InlineData("rate", "abc", "Nieprawidłowa kwota")]
    [InlineData("rate", "-1", "Kurs musi być dodatni")]
    public async Task InvalidAmountsShowErrorsBesideFieldWithoutMutation(string kind, string amount, string message)
    {
        var response = await Post("/Settings", "/Settings", ("Kind", kind), ("Category", "Jedzenie"),
            ("Currency", "EUR"), ("Amount", amount));
        var html = await Html(response);
        Assert.Contains(message, html);
        Assert.Contains("data-valmsg-for=\"Amount\"", html);
        Assert.Contains("field-validation-error", html);
        Assert.Contains("value=\"" + amount + "\"", html);
        var inactiveField = kind == "budget" ? "RateAmount" : "BudgetAmount";
        var inactiveInput = Regex.Match(html, "<input[^>]*id=\"" + inactiveField + "\"[^>]*>").Value;
        Assert.DoesNotContain("input-validation-error", inactiveInput);
        Assert.DoesNotContain("value=\"" + amount + "\"", inactiveInput);
        Assert.False(File.Exists(DataPath));
    }

    [Theory]
    [InlineData("category", "Name", " ", "Podaj nazwę kategorii")]
    [InlineData("rule", "Contains", "", "Podaj fragment opisu")]
    [InlineData("rule", "Category", "", "Wybierz kategorię")]
    [InlineData("budget", "Category", "", "Wybierz kategorię")]
    [InlineData("rate", "Currency", "12", "trzyliterowym kodem")]
    public async Task InvalidSettingsShowPolishFieldErrors(string kind, string field, string value, string message)
    {
        var html = await Html(await Post("/Settings", "/Settings", ("Kind", kind), (field, value), ("Amount", "1")));
        Assert.Contains(message, html);
        Assert.Contains("data-valmsg-for=\"" + field + "\"", html);
        Assert.False(File.Exists(DataPath));
    }

    [Theory]
    [InlineData("category", "Bez kategorii", "Nie można usunąć kategorii")]
    [InlineData("rate", "PLN", "Nie można usunąć kursu PLN")]
    [InlineData("rule", "-1", "Reguła nie istnieje")]
    public async Task ProtectedOrInvalidDeletionShowsErrorWithoutMutation(string kind, string key, string message)
    {
        var html = await Html(await Post("/Delete", "/Settings", ("kind", kind), ("key", key)));
        Assert.Contains(message, html);
        Assert.False(File.Exists(DataPath));
    }

    [Fact]
    public async Task ProtectedCategoryDeletionPreservesExistingJsonAndShowsPolishError()
    {
        Seed();
        var before = File.ReadAllText(DataPath);

        var html = await Html(await Post("/Delete", "/Settings", ("kind", "category"), ("key", "BEZ KATEGORII")));

        Assert.Contains("Nie można usunąć kategorii Bez kategorii", html);
        Assert.Contains("validation-summary-errors", html);
        Assert.Contains("Jedzenie", html);
        Assert.Equal(before, File.ReadAllText(DataPath));
    }

    [Fact]
    public async Task CorruptedJsonShowsErrorAndIsNotOverwritten()
    {
        File.WriteAllText(DataPath, "{broken");
        Assert.Contains("Błąd danych", await Get("/?month=2026-12"));
        Assert.Contains("Błąd danych", await Get("/Transactions?month=2026-12"));
        Assert.Contains("Błąd danych", await Get("/Settings"));
        Assert.Contains("Błąd danych", await Html(await Post("/Settings", "/Settings", ("Kind", "category"), ("Name", "Jedzenie"))));
        Assert.Equal("{broken", File.ReadAllText(DataPath));
    }

    [Fact]
    public async Task InvalidJsonSchemaShowsErrorAndIsNotOverwritten()
    {
        const string json = "{\"categories\":[]}";
        File.WriteAllText(DataPath, json);
        Assert.Contains("Błąd danych", await Get("/?month=2026-12"));
        Assert.Contains("Błąd danych", await Get("/Settings"));
        Assert.Equal(json, File.ReadAllText(DataPath));
    }

    [Fact]
    public async Task WritesRequireAntiforgeryToken()
    {
        var response = await client.PostAsync("/Settings", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["Kind"] = "category", ["Name"] = "Niebezpieczne"
        }));
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.False(File.Exists(DataPath));
    }

    [Fact]
    public async Task ConfiguredPathLoadsConsoleJson()
    {
        Seed();
        using var configuredFactory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
            builder.ConfigureAppConfiguration((context, configuration) => configuration.AddInMemoryCollection(
                new Dictionary<string, string?> { ["Expenses:DataPath"] = DataPath })));
        using var configuredClient = configuredFactory.CreateClient();
        var response = await configuredClient.GetAsync("/?month=2026-12");
        var html = await Html(response);
        Assert.Contains("Razem: 1 254,56 PLN", html);
        Assert.Equal(DataPath, configuredFactory.Services.GetRequiredService<IConfiguration>()["Expenses:DataPath"]);
    }

    [Fact]
    public void DefaultConfigurationUsesWydatkiJson()
    {
        using var defaultFactory = new WebApplicationFactory<Program>();
        Assert.Equal("wydatki.json", defaultFactory.Services.GetRequiredService<IConfiguration>()["Expenses:DataPath"]);
    }

    [Fact]
    public async Task HouseholdSettingsAndBatchAssignmentRenderSettlementAndPersistForCli()
    {
        await AddSetting("resident", ("Name", "Anna"));
        await AddSetting("resident", ("Name", "Bartek"));
        Assert.Contains("Anna", await Get("/Settings"));
        await Upload(Encoding.UTF8.GetBytes("data;kwota;waluta;opis\n2026-12-01;-10;PLN;Chleb\n2026-12-02;-2;EUR;Ser\n2026-12-03;-5;PLN;Pomijany"));
        var transactions = await Get("/Transactions?month=2026-12");
        Assert.Contains("name=\"Numbers\" value=\"1\"", transactions);
        Assert.Contains("Nieprzypisany", transactions);
        Assert.Contains("Przypisz zaznaczone wydatki", transactions);
        Assert.Contains("Rozliczenie", transactions);
        var response = await PostAssignments([1, 2], "Anna", "Anna=2;Bartek=1");
        Assert.Equal(HttpStatusCode.Found, response.StatusCode);
        var html = await Get("/Settlement?month=2026-12");
        Assert.Contains("Pominięte wydatki: 1; suma: 5,00 PLN", html);
        Assert.Matches("/Transactions\\?month=2026-12&unassigned=(?i:true)", html);
        Assert.Contains("Bartek → Anna: 6,33 PLN", html);
        Assert.Contains("19,00", html);
        Assert.Contains("12,67", html);
        Assert.Contains("6,33", html);
        var unassigned = await Get("/Transactions?month=2026-12&unassigned=true");
        Assert.Contains("Pomijany", unassigned);
        Assert.DoesNotContain("Chleb", unassigned);
        Assert.DoesNotContain("Ser</td>", unassigned);
        using var output = new StringWriter();
        using var error = new StringWriter();
        Assert.Equal(0, Cli.Run(["--data", DataPath, "settle", "2026-12"], output, error));
        Assert.Contains("Bartek → Anna: 6,33 PLN", output.ToString());
        Assert.Equal("Anna", new JsonStore().Load(DataPath).Transactions[1].Payer);
    }

    [Fact]
    public async Task AssignmentDefaultsToEqualSharesAndSupportsSingleTransactionReplacement()
    {
        SeedHousehold();
        Assert.Equal(HttpStatusCode.Found, (await PostAssignments([1, 2], "Anna")).StatusCode);
        var data = new JsonStore().Load(DataPath);
        Assert.All(data.Transactions, transaction => Assert.Equal(2, transaction.Shares!.Count));
        Assert.All(data.Transactions.SelectMany(transaction => transaction.Shares!), share => Assert.Equal(1m, share.Weight));
        Assert.Equal(HttpStatusCode.Found, (await PostAssignments([2], "Bartek", "Bartek")).StatusCode);
        data = new JsonStore().Load(DataPath);
        Assert.Equal("Anna", data.Transactions[0].Payer);
        Assert.Equal("Bartek", data.Transactions[1].Payer);
        Assert.Single(data.Transactions[1].Shares!);
        Assert.DoesNotContain("skipped-warning", await Get("/Settlement?month=2026-12"));
    }

    [Fact]
    public async Task SettlementPageChargesAllRemainingCentsToPayerAddedLast()
    {
        foreach (var resident in new[] { "Anna", "Bartek", "Celina" })
            await AddSetting("resident", ("Name", resident));
        await Upload(Encoding.UTF8.GetBytes("data;kwota;waluta;opis\n2026-12-01;-10;PLN;Zakup"));
        Assert.Equal(HttpStatusCode.Found, (await PostAssignments([1], "Celina")).StatusCode);
        var html = await Get("/Settlement?month=2026-12");
        Assert.Contains("<td>Celina</td><td>10,00</td><td>3,34</td><td>6,66</td>", html);
        Assert.Contains("<td>Anna</td><td>0,00</td><td>3,33</td><td>-3,33</td>", html);
        Assert.Contains("Anna → Celina: 3,33 PLN", html);
        Assert.Contains("Bartek → Celina: 3,33 PLN", html);
    }

    [Theory]
    [InlineData("Anna", "Anna=0", "Wagi muszą być dodatnie")]
    [InlineData("Anna", "Anna=abc", "Błąd danych")]
    [InlineData("Anna", "Nieznany=1", "Nieznany domownik")]
    [InlineData("", "", "Wybierz płatnika")]
    public async Task InvalidAssignmentShowsValidationWithoutSaving(string payer, string weights, string message)
    {
        SeedHousehold();
        var before = File.ReadAllText(DataPath);
        var html = await Html(await PostAssignments([1, 2], payer, weights));
        Assert.Contains(message, html);
        Assert.Contains("validation-summary-errors", html);
        Assert.Equal(before, File.ReadAllText(DataPath));
    }

    [Fact]
    public async Task InvalidBatchAndMissingSelectionAreAtomicAndProtectedAgainstCsrf()
    {
        SeedHousehold();
        var before = File.ReadAllText(DataPath);
        Assert.Contains("Nieprawidłowy numer transakcji", await Html(await PostAssignments([1, 99], "Anna")));
        Assert.Contains("Wybierz co najmniej jedną transakcję", await Html(await PostAssignments([], "Anna")));
        var response = await client.PostAsync("/Assign", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["Numbers"] = "1", ["Payer"] = "Anna", ["Month"] = "2026-12"
        }));
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(before, File.ReadAllText(DataPath));
    }

    [Fact]
    public async Task SettlementShowsMissingRateErrorEmptyMonthAndInvalidMonthWithoutPartialBalances()
    {
        SeedHousehold();
        var data = new JsonStore().Load(DataPath);
        data.Transactions.Add(new(new DateOnly(2026, 12, 3), -1m, "CHF", "Franki"));
        new JsonStore().Save(DataPath, data);
        var html = await Get("/Settlement?month=2026-12");
        Assert.Contains("Brak kursu waluty CHF", html);
        Assert.DoesNotContain("<caption>Domownicy", html);
        Assert.Contains("Brak przelewów", await Get("/Settlement?month=2026-11"));
        Assert.Contains("Miesiąc musi mieć format", await Get("/Settlement?month=2026-13"));
        await AddSetting("rate", ("Currency", "CHF"), ("Amount", "4,75"));
        Assert.Contains("Pominięte wydatki: 3; suma: 23,75 PLN", await Get("/Settlement?month=2026-12"));
    }

    [Fact]
    public async Task ResidentValidationAndLegacyDataRemainUsable()
    {
        Seed();
        var originalTransactions = new JsonStore().Load(DataPath).Transactions.ToArray();
        Assert.Contains("Pominięte wydatki: 2; suma: 1 254,56 PLN", await Get("/Settlement?month=2026-12"));
        await AddSetting("resident", ("Name", "Anna"));
        await AddSetting("resident", ("Name", "anna"));
        Assert.Single(new JsonStore().Load(DataPath).Residents);
        Assert.Contains("Podaj nazwę domownika", await Html(await Post("/Settings", "/Settings", ("Kind", "resident"), ("Name", " "))));
        Assert.Contains("Nazwa domownika nie może zawierać", await Html(await Post("/Settings", "/Settings", ("Kind", "resident"), ("Name", "Anna=1"))));
        Assert.Equal(originalTransactions, new JsonStore().Load(DataPath).Transactions);
    }

    private void SeedHousehold()
    {
        var data = new ExpenseData { Residents = ["Anna", "Bartek"] };
        data.Transactions.AddRange([
            new(new DateOnly(2026, 12, 1), -10m, "PLN", "Chleb"),
            new(new DateOnly(2026, 12, 2), -2m, "EUR", "Ser")
        ]);
        new JsonStore().Save(DataPath, data);
    }

    private async Task<HttpResponseMessage> PostAssignments(int[] numbers, string payer, string weights = "")
    {
        var fields = new List<KeyValuePair<string, string>>
        {
            new("__RequestVerificationToken", await Token("/Transactions?month=2026-12")),
            new("Month", "2026-12"), new("Payer", payer), new("Weights", weights)
        };
        fields.AddRange(numbers.Select(number => new KeyValuePair<string, string>("Numbers", number.ToString())));
        return await client.PostAsync("/Assign", new FormUrlEncodedContent(fields));
    }

    private void Seed()
    {
        var data = new ExpenseData();
        var service = new ExpenseService(data);
        service.AddRule("biedronka", "Jedzenie");
        service.SetBudget("Jedzenie", 1000);
        service.SetBudget("Oszczędności", 100);
        data.Transactions.AddRange([
            new(new DateOnly(2026, 12, 15), -1234.56m, "PLN", "Biedronka"),
            new(new DateOnly(2026, 12, 16), -5, "USD", "Bilet"),
            new(new DateOnly(2026, 11, 15), -9999, "PLN", "Stary zakup")
        ]);
        new JsonStore().Save(DataPath, data);
    }

    private async Task<string> Get(string path) => await Html(await client.GetAsync(path));

    private static async Task<string> Html(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());
    }

    private async Task<string> Token(string path)
    {
        var html = await Get(path);
        var match = Regex.Match(html, "name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"");
        Assert.True(match.Success, "Brak tokenu anty-CSRF w formularzu.");
        return match.Groups[1].Value;
    }

    private async Task<HttpResponseMessage> Post(string path, string formPage, params (string Key, string Value)[] fields)
    {
        var values = fields.ToDictionary(field => path == "/AddRecurring" ? "Recurring." + field.Key : field.Key, field => field.Value);
        values["__RequestVerificationToken"] = await Token(formPage);
        return await client.PostAsync(path, new FormUrlEncodedContent(values));
    }

    private async Task AddSetting(string kind, params (string Key, string Value)[] fields)
    {
        var response = await Post("/Settings", "/Settings", [("Kind", kind), .. fields]);
        Assert.Equal(HttpStatusCode.Found, response.StatusCode);
        Assert.Equal("/Settings", response.Headers.Location?.ToString());
    }

    private async Task Delete(string kind, string key)
    {
        var response = await Post("/Delete", "/Settings", ("kind", kind), ("key", key));
        Assert.Equal(HttpStatusCode.Found, response.StatusCode);
    }

    private async Task<string> Upload(byte[] bytes, string name = "bank.csv")
    {
        using var body = new MultipartFormDataContent();
        body.Add(new StringContent(await Token("/Import")), "__RequestVerificationToken");
        body.Add(new ByteArrayContent(bytes), "File", name);
        return await Html(await client.PostAsync("/Import", body));
    }

    public void Dispose()
    {
        client.Dispose();
        factory.Dispose();
        directory.Dispose();
    }
}
