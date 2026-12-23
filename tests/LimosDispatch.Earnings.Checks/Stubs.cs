global using LimosDispatch.Core.Models;
global using LimosDispatch.Core.Services;
global using LimosDispatch.Mobile.Helpers;
global using LimosDispatch.Mobile.Services;
namespace LimosDispatch.Mobile.Services
{
    public sealed class LocalizationService
    {
        public static LocalizationService Instance { get; } = new();
        public event EventHandler? Changed;
        public static string Text(string text) => text;
    }
    public sealed class NavigationService
    {
        public Task PushAsync<T>() => Task.CompletedTask;
        public Task<bool> ConfirmAsync(string title, string text) => Task.FromResult(false);
    }
    public static class CompanySettingsService { public static string Currency => "USD"; }
    public sealed class StatementExportService
    {
        public Task CsvAsync(Statement s, CompanyInfo c, string? period = null) => Task.CompletedTask;
        public Task PdfAsync(Statement s, CompanyInfo c, string? period = null) => Task.CompletedTask;
    }
}
namespace LimosDispatch.Mobile.Pages { public sealed class PaySystemsPage; public sealed class DriverBalancesPage; }


