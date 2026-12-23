using System.Net;
using System.Text;
using System.Text.Json;
using LimosDispatch.Core.GenericRepository;
using LimosDispatch.Mobile.ViewModels;

int checks = 0;
void Check(bool ok, string message) { if (!ok) throw new Exception(message); Console.WriteLine("PASS " + message); checks++; }
async Task Until(Func<bool> ready) { for (int i = 0; i < 100 && !ready(); i++) await Task.Delay(10); Check(ready(), "Asynchronous operation completed"); }
using var http = new HttpClient(new LoginHandler()) { BaseAddress = new("https://example.test/") };
var auth = new AuthService(http, new SessionStore());
await auth.LoginAsync("test", "admin@example.test", "test-password");
auth.SetUser(new UserProfile { Company = "test", Role = "Admin" });
var repository = new ProbeRepository();
var compact = new CompactWorkspaceService(repository);
var vm = new EarningsViewModel(auth, new FinanceService(repository, auth), compact, new NavigationService(), new StatementExportService());
vm.PropertyChanged += (_, change) => { if (change.PropertyName == nameof(vm.IsBusy) && vm.IsBusy) vm.RefreshCommand.Execute(null); };
await vm.LoadAsync();
Check(repository.Calls.Count == 3, "Initial Earnings load makes three requests regardless of driver count");
Check(repository.Calls.All(path => path != "api/workspace" && !path.StartsWith("api/records")), "Earnings never downloads full workspace or full records");
Check(vm.DriverTotals.Count == 12 && vm.Statement.DriverId == "payroll-0", "All driver profiles remain listed while only selected statement loads");
Check(repository.Calls.Count(path => path.Contains("statement?")) == 1, "Selected statement is not downloaded a second time");
Check(vm.VisibleRows.Count == 15 && vm.HasMoreRows && vm.Statement.Rows.Count == 41, "Statement initially renders only 15 cards while retaining all export rows");
vm.MoreRowsCommand.Execute(null);
Check(vm.VisibleRows.Count == 30, "Load more appends the next statement batch");
vm.MoreRowsCommand.Execute(null);
Check(vm.VisibleRows.Count == 41 && !vm.HasMoreRows && vm.VisibleRows.Select(r => r.Id).Distinct().Count() == 41, "Statement batches retain every row exactly once");
vm.SelectedDriver = vm.Drivers[1];
await Until(() => vm.Statement.DriverId == "payroll-1" && !vm.StatementBusy);
Check(repository.Calls.Count == 4, "Selecting another driver fetches only that statement");
vm.SelectedDriver = vm.Drivers[0];
await Until(() => vm.Statement.DriverId == "payroll-0" && !vm.StatementBusy);
Check(repository.Calls.Count == 4, "Switching back reuses a statement for the same applied date range");
await vm.ChangeRangeAsync(new(2026, 11, 3), new(2026, 12, 17));
Check(repository.Calls.Last(path => path.Contains("statement?")).Contains("from=2026-11-03&to=2026-12-17"), "Applied start and end dates reach R12 statement API unchanged");
Check(!vm.HasCollectionMetrics && repository.Calls.All(path => !path.Contains("keys=trips")), "Collection details and all-driver statements are not prefetched");
repository.ReportFails = true;
await vm.LoadAsync();
Check(vm.HasError && vm.Statement.DriverId == "payroll-0", "A report failure does not discard a successful driver statement");
repository.ReportFails = false; repository.Block = true;
var pending = vm.LoadAsync();
await Until(() => repository.Waiting);
vm.Stop(); await pending;
Check(!vm.IsBusy && !vm.HasError, "Leaving Earnings cancels pending requests without leaving a spinner or error");
repository.Block = false;
await vm.LoadAsync();
Check(!vm.IsBusy && vm.Statement.DriverId == "payroll-0", "Returning after cancellation can load normally");
repository.Calls.Clear();
await compact.ReservationsAsync(2, "Past", "Partner & One");
Check(repository.Calls.Single().Contains("page=2&pageSize=50&period=Past&search=Partner%20%26%20One"), "Reservation pagination sends exactly one requested page and escapes search");
Console.WriteLine($"{checks} Earnings and R12 performance checks passed.");

sealed class ProbeRepository : IGenericRepository
{
    public List<string> Calls { get; } = [];
    public bool ReportFails, Block, Waiting;

    public async Task<T> GetAsync<T>(string path, CancellationToken ct = default)
    {
        Calls.Add(path);
        if (path.StartsWith("api/reports"))
        {
            if (ReportFails) throw new HttpRequestException();
            return (T)(object)new FinancialReport { Revenue = 100, NetProfit = 50 };
        }
        if (path == "api/financial-adjustments/drivers") return (T)(object)new PayrollDrivers { Drivers = Enumerable.Range(0, 12).Select(i => new Driver { Id = "payroll-" + i, Name = "Driver " + i }).ToList() };
        if (path.StartsWith("api/financial-adjustments/statement"))
        {
            if (Block) { Waiting = true; try { await Task.Delay(Timeout.Infinite, ct); } finally { Waiting = false; } }
            var id = path.Split("&driverId=")[1];
            return (T)(object)new EarningsEnvelope { Statement = new Statement { DriverId = id, Total = 25, Rows = Enumerable.Range(0, 41).Select(i => new EarningRow { Id = "row-" + i }).ToList() }, Token = "period-token", CanEdit = true };
        }
        if (path.StartsWith("api/workspace-compact/reservation-list")) return (T)(object)new ReservationPage { Page = 2, PageSize = 50 };
        throw new Exception("Unexpected read: " + path);
    }
    public Task<T> PostAsync<T>(string path, object body, CancellationToken ct = default) => throw new Exception("Unexpected write");
    public Task<T> PutAsync<T>(string path, object body, CancellationToken ct = default) => throw new Exception("Unexpected write");
    public Task<T> DeleteAsync<T>(string path, CancellationToken ct = default) => throw new Exception("Unexpected write");
    public Task<T> DeleteAsync<T>(string path, object body, CancellationToken ct = default) => throw new Exception("Unexpected write");
}
sealed class LoginHandler : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{\"accessToken\":\"test\",\"refreshToken\":\"test\",\"expiresAt\":\"2099-01-01T00:00:00Z\"}", Encoding.UTF8, "application/json") });
}
sealed class SessionStore : ISessionStore
{
    public Task<TokenPair?> LoadAsync() => Task.FromResult<TokenPair?>(null);
    public Task SaveAsync(TokenPair tokens) => Task.CompletedTask;
    public Task ClearAsync() => Task.CompletedTask;
}

