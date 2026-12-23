using System.Collections.ObjectModel;
using LimosDispatch.Core.Helpers;
namespace LimosDispatch.Mobile.ViewModels;
public sealed record DriverEarnings(string Name, decimal? Total, string Contract, string Error = "")
{
    public string TotalText => Total is { } value ? value.ToString("N2", LimosDispatch.Core.Helpers.DisplayCulture.Numbers) + " " + CompanySettingsService.Currency : LocalizationService.Text(string.IsNullOrEmpty(Error) ? "Not loaded" : "Needs review");
}
public sealed class EarningsViewModel : BaseViewModel
{
    private readonly AuthService auth;
    private readonly FinanceService finance;
    private readonly CompactWorkspaceService compact;
    private readonly StatementExportService export;
    private readonly NavigationService nav;
    private Statement statement = new();
    private FinancialReport report = new();
    private CompanyInfo company = new();
    private EarningsEnvelope? envelope;
    private Driver? driver;
    private bool selecting, extraBusy, statementBusy;
    private CancellationTokenSource? loading;
    private int generation;
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, EarningsEnvelope> statementCache = new();
    private DateTime month = new(DateTime.Today.Year, DateTime.Today.Month, 1);
    public DateTime ReportFrom { get; private set; } = new(DateTime.Today.Year, DateTime.Today.Month, 1);
    public DateTime ReportTo { get; private set; } = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1).AddMonths(1).AddDays(-1);
    public DateTime Month { get => month; set => Set(ref month, value); }
    public string PeriodLabel => $"{ReportFrom:dd MMM yyyy} – {ReportTo:dd MMM yyyy}";
    public Statement Statement { get => statement; private set { Set(ref statement, value); VisibleRows.Clear(); AppendRows(); Raise(nameof(CanFinalize)); } }
    public ObservableCollection<EarningRow> VisibleRows { get; } = [];
    public bool HasMoreRows => VisibleRows.Count < Statement.Rows.Count;
    public AsyncCommand MoreRowsCommand { get; }
    private void AppendRows()
    {
        foreach (var row in Statement.Rows.Skip(VisibleRows.Count).Take(15)) VisibleRows.Add(row);
        Raise(nameof(HasMoreRows));
    }
    public FinancialReport Report { get => report; private set => Set(ref report, value); }
    public ObservableCollection<Driver> Drivers { get; } = [];
    public ObservableCollection<DriverEarnings> DriverTotals { get; } = [];
    public Driver? SelectedDriver { get => driver; set { if (Set(ref driver, value) && !selecting) _ = LoadSelectedAsync(); } }
    public bool CanReport => auth.User?.Can("Reports") == true;
    public bool CanViewDrivers => auth.User?.Can("Payouts") == true;
    public bool CanManagePay => auth.User?.Can("Payouts", "Edit") == true;
    public bool StatementBusy { get => statementBusy; private set { Set(ref statementBusy, value); Raise(nameof(CanFinalize)); } }
    public bool CanFinalize => !StatementBusy && CanManagePay && envelope?.CanEdit == true && !Statement.Finalized && !Statement.NeedsReview && (Statement.Rows.Count > 0 || Statement.IsSalary);
    public decimal Net => Report.NetProfit;
    public decimal Revenue => Report.Revenue;
    public decimal Wages => Report.DriverWages;
    public decimal Expenses => Report.Operating;
    public decimal Collected { get; private set; }
    public decimal Outstanding { get; private set; }
    public decimal PayrollPaid { get; private set; }
    public bool HasCollectionMetrics { get; private set; }
    public bool CanLoadCollection => CanReport && auth.User?.Can("Reservations") == true && auth.User.Can("Expenses");
    public bool ExtraBusy { get => extraBusy; private set => Set(ref extraBusy, value); }
    public string FinancialNote => LocalizationService.Text(Report.Note);
    public bool IsDispatcher => CanReport;
    public bool HasIssues => Report.Issues.Count > 0;
    public string Issues => string.Join("\n", Report.Issues);
    public AsyncCommand CsvCommand { get; }
    public AsyncCommand PdfCommand { get; }
    public AsyncCommand FinalizeCommand { get; }
    public AsyncCommand PaySystemsCommand { get; }
    public AsyncCommand BalancesCommand { get; }
    public AsyncCommand LoadTotalsCommand { get; }
    public AsyncCommand LoadCollectionCommand { get; }
    public EarningsViewModel(AuthService auth, FinanceService finance, CompactWorkspaceService compact, NavigationService nav, StatementExportService export)
    {
        this.auth = auth; this.finance = finance; this.compact = compact; this.nav = nav; this.export = export;
        RefreshCommand = new(LoadAsync);
        MoreRowsCommand = new(() => { AppendRows(); return Task.CompletedTask; });
        CsvCommand = new(() => Run(() => export.CsvAsync(Statement, company, PeriodLabel)));
        PdfCommand = new(() => Run(() => export.PdfAsync(Statement, company, PeriodLabel)));
        PaySystemsCommand = new(() => Run(() => nav.PushAsync<Pages.PaySystemsPage>()));
        BalancesCommand = new(() => Run(() => nav.PushAsync<Pages.DriverBalancesPage>()));
        LoadTotalsCommand = new(() => LoadExtraAsync(LoadTotalsAsync));
        LoadCollectionCommand = new(() => LoadExtraAsync(LoadCollectionsAsync));
        FinalizeCommand = new(() => Run(async () =>
        {
            if (!CanFinalize || envelope is null || string.IsNullOrWhiteSpace(envelope.Token)) throw new InvalidOperationException("Refresh and review this statement before finalizing.");
            if (!await nav.ConfirmAsync("Finalize statement", LocalizationService.Text("Finalize this reviewed statement? Its rules and amounts will be preserved."))) return;
            await finance.FinalizeRangeAsync(Statement, ReportFrom, ReportTo, envelope.Token);
            statementCache.Clear(); await FetchStatementAsync(loading?.Token ?? default);
        }));
    }
    public void Stop()
    {
        generation++; loading?.Cancel(); IsBusy = false;
    }
    public Task ChangeRangeAsync(DateTime from, DateTime to)
    {
        ReportFrom = from.Date; ReportTo = to.Date; Month = new(to.Year, to.Month, 1); Raise(nameof(PeriodLabel));
        return LoadCoreAsync(false);
    }
    public override Task LoadAsync() => IsBusy ? Task.CompletedTask : LoadCoreAsync(false);
    private async Task LoadCoreAsync(bool debounce)
    {
        loading?.Cancel(); loading?.Dispose(); loading = new();
        var ct = loading.Token; var ticket = ++generation;
        System.Diagnostics.Debug.WriteLine($"[EarningsLoad] Applied {ReportFrom:yyyy-MM-dd} to {ReportTo:yyyy-MM-dd}");
        IsBusy = true; Error = "";
        try
        {
            if (debounce) await Task.Delay(350, ct);
            if (ReportFrom > ReportTo) throw new InvalidOperationException("Choose a valid date range.");
            Report = new(); Statement = new(); envelope = null; Raise(string.Empty);
            statementCache.Clear(); HasCollectionMetrics = false; DriverTotals.Clear(); Raise(nameof(HasCollectionMetrics));
            // Independent sections complete separately; one failed report must not hide a valid statement.
            var errors = new List<string>();
            async Task Section(Func<Task> work)
            {
                try { await work(); }
                catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
                catch (Exception ex) { if (!ct.IsCancellationRequested) errors.Add(UserFeedback.Message(ex)); }
            }
            var reportWork = CanReport ? Section(async () =>
            {
                var result = await finance.ReportAsync(ReportFrom, ReportTo, ct);
                ct.ThrowIfCancellationRequested(); Report = result; Raise(string.Empty);
            }) : Task.CompletedTask;
            var statementWork = Section(async () =>
            {
                if (CanViewDrivers)
                {
                    var selected = driver?.PayrollId;
                    var list = await compact.PayrollDriversAsync(ct); ct.ThrowIfCancellationRequested();
                    selecting = true;
                    try
                    {
                        Drivers.Clear(); foreach (var row in list) Drivers.Add(row);
                        driver = Drivers.FirstOrDefault(row => row.PayrollId == selected) ?? Drivers.FirstOrDefault();
                        Raise(nameof(SelectedDriver));
                        foreach (var row in Drivers) DriverTotals.Add(new(row.Name, null, ""));
                    }
                    finally { selecting = false; }
                }
                if (auth.User?.IsDriver == true || driver is not null) await FetchStatementAsync(ct);
                else { Statement = new(); envelope = null; }
            });
            await Task.WhenAll(reportWork, statementWork);
            if (ticket == generation) Error = string.Join("\n", errors.Distinct());
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        catch (Exception ex) { if (ticket == generation) Error = UserFeedback.Message(ex); }
        finally { if (ticket == generation) IsBusy = false; }
    }
    private CancellationToken ActiveToken()
    {
        if (loading is null || loading.IsCancellationRequested)
        {
            loading?.Dispose(); loading = new();
        }
        return loading.Token;
    }
    private async Task LoadSelectedAsync()
    {
        var token = ActiveToken();
        StatementBusy = true; Statement = new(); envelope = null;
        var selected = driver;
        try { await FetchStatementAsync(token); }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex) { Error = UserFeedback.Message(ex); }
        finally { if (selected == driver) StatementBusy = false; }
    }
    private int statementRequest;
    private async Task FetchStatementAsync(CancellationToken ct)
    {
        var request = ++statementRequest;
        var id = CanViewDrivers ? driver?.PayrollId : null;
        if (CanViewDrivers && string.IsNullOrWhiteSpace(id)) return;
        var from = ReportFrom; var to = ReportTo; var key = $"{from:yyyy-MM-dd}|{to:yyyy-MM-dd}|{id}";
        if (!statementCache.TryGetValue(key, out var result))
        {
            result = await compact.StatementAsync(from, to, id, ct); ct.ThrowIfCancellationRequested();
            statementCache[key] = result;
        }
        if (request != statementRequest || ReportFrom != from || ReportTo != to) return;
        envelope = result; Statement = result.Statement; company = result.Company;
        UpdateDriverTotal(id, result);
    }
    private void UpdateDriverTotal(string? id, EarningsEnvelope result)
    {
        var index = Drivers.ToList().FindIndex(row => row.PayrollId == id);
        if (index >= 0 && index < DriverTotals.Count) DriverTotals[index] = new(Drivers[index].Name, result.Statement.Total, result.Statement.Contract);
    }
    private async Task LoadExtraAsync(Func<CancellationToken, Task> action)
    {
        if (ExtraBusy || IsBusy || StatementBusy) return;
        ExtraBusy = true; var ct = ActiveToken();
        try { await action(ct); }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        catch (Exception ex) { Error = UserFeedback.Message(ex); }
        finally { ExtraBusy = false; }
    }
    private async Task LoadTotalsAsync(CancellationToken ct)
    {
        // Explicit request only; reuse the selected statement and limit concurrency.
        using var throttle = new SemaphoreSlim(3);
        var from = ReportFrom; var to = ReportTo;
        await Task.WhenAll(Drivers.ToList().Select(async row =>
        {
            await throttle.WaitAsync(ct);
            try
            {
                var key = $"{from:yyyy-MM-dd}|{to:yyyy-MM-dd}|{row.PayrollId}";
                if (!statementCache.TryGetValue(key, out var value))
                {
                    value = await compact.StatementAsync(from, to, row.PayrollId, ct); ct.ThrowIfCancellationRequested(); statementCache[key] = value;
                }
                UpdateDriverTotal(row.PayrollId, value);
            }
            finally { throttle.Release(); }
        }));
    }
    private async Task LoadCollectionsAsync(CancellationToken ct)
    {
        if (!CanLoadCollection) return;
        var from = ReportFrom.ToString("yyyy-MM-dd"); var to = ReportTo.ToString("yyyy-MM-dd");
        var data = await compact.ModulesAsync("trips,expenses", ct); ct.ThrowIfCancellationRequested();
        bool InRange(string date) => date.Length >= 10 && string.CompareOrdinal(date[..10], from) >= 0 && string.CompareOrdinal(date[..10], to) <= 0;
        var trips = FinanceService.Read(data, "trips", new List<Trip>()).Where(row => !row.IsTest && InRange(row.Date)).ToList();
        Collected = trips.Where(row => row.Paid == "Paid" && row.Status is not ("Cancelled" or "No-show")).Sum(row => row.Price);
        Outstanding = trips.Where(row => row.Status == "Completed" && row.Paid is not ("Paid" or "Refunded")).Sum(row => row.Price);
        PayrollPaid = FinanceService.Read(data, "expenses", new List<Expense>()).Where(row => InRange(row.Date) && row.CostKind == "Driver payroll payment").Sum(row => row.Amount);
        HasCollectionMetrics = true; Raise(string.Empty);
    }
}







