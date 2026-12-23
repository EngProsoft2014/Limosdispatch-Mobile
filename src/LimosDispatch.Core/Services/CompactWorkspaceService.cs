using System.Text.Json;
using LimosDispatch.Core.GenericRepository;
using LimosDispatch.Core.Models;

namespace LimosDispatch.Core.Services;

public sealed class ReservationPage
{
    public Dictionary<string, JsonElement> Data { get; set; } = [];
    public long Version { get; set; }
    public int Total { get; set; }
    public int PeriodTotal { get; set; }
    public int Page { get; set; }
    public int PageSize { get; set; }
    public List<Trip> Trips => Data.TryGetValue("trips", out var rows)
        ? rows.Deserialize<List<Trip>>(ApiRepository.Json) ?? [] : [];
}

public sealed class ExpensePage
{
    public Dictionary<string, JsonElement> Data { get; set; } = [];
    public long Version { get; set; }
    public int Total { get; set; }
    public int Page { get; set; }
    public int PageSize { get; set; }
}

public sealed class PayrollDrivers { public List<Driver> Drivers { get; set; } = []; }

public sealed class CompactWorkspaceService(IGenericRepository api)
{
    public async Task<Records<Expense>> ExpensesAsync(CancellationToken ct = default)
    {
        var result = new Records<Expense>();
        for (int page = 1; ; page++)
        {
            var batch = await api.GetAsync<ExpensePage>($"api/workspace-compact/expenses?page={page}&pageSize=50&filter=All", ct);
            ct.ThrowIfCancellationRequested();
            if (page == 1) result.Version = batch.Version;
            else if (result.Version != batch.Version) throw new InvalidOperationException("Expenses changed while loading. Refresh and try again.");
            var rows = await Task.Run(() => batch.Data.TryGetValue("expenses", out var value)
                ? value.Deserialize<List<Expense>>(ApiRepository.Json) ?? [] : new List<Expense>(), ct);
            result.Rows.AddRange(rows);
            if (result.Rows.Count >= batch.Total) return result;
            if (rows.Count == 0) throw new InvalidDataException("The expense list is incomplete. Refresh and try again.");
        }
    }
    public async Task<Receipt> ExpenseReceiptAsync(string id, string name, CancellationToken ct = default)
    {
        var bytes = await api.GetAsync<byte[]>("api/workspace-compact/media?module=expenses&id=" + Uri.EscapeDataString(id) + "&field=receipt&index=0", ct);
        return LimosDispatch.Core.Helpers.ReceiptFiles.Create(string.IsNullOrWhiteSpace(name) ? "receipt" : name, bytes);
    }

    public Task<WorkspaceEnvelope> ModulesAsync(string keys, CancellationToken ct = default, string? trip = null) =>
        api.GetAsync<WorkspaceEnvelope>("api/workspace-compact/modules?keys=" + Uri.EscapeDataString(keys)
            + (trip is null ? "" : "&trip=" + Uri.EscapeDataString(trip)), ct);
    public Task<WorkspaceEnvelope> ShellAsync(CancellationToken ct = default) =>
        api.GetAsync<WorkspaceEnvelope>("api/workspace-compact/shell", ct);

    public Task<ReservationPage> ReservationsAsync(int page, string period, string search, CancellationToken ct = default, string? from = null, string? to = null)
    {
        if (page < 1 || period is not ("All" or "Upcoming" or "Past")) throw new ArgumentException("Invalid reservation page.");
        return api.GetAsync<ReservationPage>($"api/workspace-compact/reservation-list?page={page}&pageSize=50&period={period}&search={Uri.EscapeDataString(search)}"
            + (from is null ? "" : "&from=" + Uri.EscapeDataString(from))
            + (to is null ? "" : "&to=" + Uri.EscapeDataString(to)), ct);
    }

    public async Task<List<Driver>> PayrollDriversAsync(CancellationToken ct = default)
    {
        var result = await api.GetAsync<PayrollDrivers>("api/financial-adjustments/drivers", ct);
        foreach (var driver in result.Drivers)
            if (string.IsNullOrWhiteSpace(driver.PayrollId)) driver.PayrollId = driver.Id;
        return result.Drivers;
    }
    public Task<EarningsEnvelope> StatementAsync(DateTime from, DateTime to, string? driverId, CancellationToken ct = default)
    {
        if (from.Date > to.Date) throw new ArgumentException("Choose a valid date range.");
        return api.GetAsync<EarningsEnvelope>($"api/financial-adjustments/statement?from={from:yyyy-MM-dd}&to={to:yyyy-MM-dd}"
            + (string.IsNullOrWhiteSpace(driverId) ? "" : "&driverId=" + Uri.EscapeDataString(driverId)), ct);
    }
    public async Task<(JsonElement Row, long Version)> TripAsync(string id, CancellationToken ct = default)
    {
        var result = await ModulesAsync("trips", ct, id);
        var rows = FinanceService.Read(result, "trips", new List<JsonElement>());
        var row = rows.SingleOrDefault(row => FinanceService.Id(row) == id);
        if (row.ValueKind != JsonValueKind.Object) throw new InvalidOperationException("Journey no longer exists.");
        return (row, result.Version);
    }
    public Task<JsonElement> SaveRowAsync(string module, object row, long version, string action, CancellationToken ct = default) =>
        api.PutAsync<JsonElement>("api/workspace-compact/changes", new
        {
            version,
            changes = new Dictionary<string, object> { [module] = new { upserts = new[] { row }, deletes = Array.Empty<string>() } },
            action
        }, ct);
    public async Task<Trip> UpdateTripAsync(string id, JsonElement original, Dictionary<string, object?> patch, CancellationToken ct = default)
    {
        var fresh = await TripAsync(id, ct);
        if (!FinanceService.Equal(fresh.Row, original)) throw new InvalidOperationException("Data changed on the server. Refresh and review before saving again.");
        var complete = original.Deserialize<Dictionary<string, object?>>(ApiRepository.Json)!;
        foreach (var field in patch) complete[field.Key] = field.Value;
        await SaveRowAsync("trips", complete, fresh.Version, "Update reservation", ct);
        return (await TripAsync(id, ct)).Row.Deserialize<Trip>(ApiRepository.Json)!;
    }
    public Task<JsonElement> CanCreateCustomerAsync(CancellationToken ct = default) =>
        api.GetAsync<JsonElement>("api/workspace-compact/customers/create", ct);
    public Task<JsonElement> CreateCustomerAsync(Dictionary<string, object?> row, long version, CancellationToken ct = default)
    {
        var body = new Dictionary<string, object?>(row) { ["version"] = version };
        return api.PostAsync<JsonElement>("api/workspace-compact/customers/create", body, ct);
    }
}
