using System.Globalization;
using Microsoft.AspNetCore.Localization;
using Wydatki.Web;

var builder = WebApplication.CreateBuilder(new WebApplicationOptions
{
    Args = args,
    ContentRootPath = AppContext.BaseDirectory,
    WebRootPath = Path.Combine(AppContext.BaseDirectory, "wwwroot")
});
builder.Services.AddControllersWithViews();
builder.Services.AddSingleton(provider => new ExpenseRepository(
    provider.GetRequiredService<IConfiguration>()["Expenses:DataPath"] ?? "wydatki.json"));
var app = builder.Build();
var polish = CultureInfo.GetCultureInfo("pl-PL");
app.UseRequestLocalization(new RequestLocalizationOptions
{
    DefaultRequestCulture = new RequestCulture(polish),
    SupportedCultures = [polish],
    SupportedUICultures = [polish]
});
app.UseStaticFiles();
app.MapControllerRoute("default", "{action=Index}", new { controller = "Expenses" });
app.Run();

public partial class Program;
