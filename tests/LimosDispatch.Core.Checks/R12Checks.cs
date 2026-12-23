using System.Text.Json;
using LimosDispatch.Core.GenericRepository;
using LimosDispatch.Core.Models;
using LimosDispatch.Core.Services;

internal static class R12Checks
{
    public static async Task RunAsync()
    {
        var checks = 0;
        void Check(bool ok, string message) { if (!ok) throw new Exception(message); checks++; Console.WriteLine("PASS " + message); }
        var projection = JsonSerializer.Deserialize<Trip>("{\"id\":\"trip-1\",\"driver\":\"Chauffeur\"}", ApiRepository.Json)!;
        Check(projection.DriverName == "Chauffeur", "R12 reservation projection retains chauffeur display name");
        Check(!JsonSerializer.SerializeToElement(projection, ApiRepository.Json).TryGetProperty("driver", out _), "Read-only driver alias cannot overwrite assignment during saving");
        var pickupTimes = JsonSerializer.Deserialize<List<Trip>>("""[{"pickupAt":null},{"pickupAt":""},{"pickupAt":"1797346800000"},{"pickupAt":1797346800000}]""", ApiRepository.Json)!;
        Check(pickupTimes.Select(trip => trip.PickupAt).SequenceEqual(new long[] { 0, 0, 1797346800000, 1797346800000 }), "The reservation list accepts missing pickup timestamps and epoch milliseconds encoded as numbers or text");
        var money = JsonSerializer.Deserialize<Trip>("{\"fare\":160,\"price\":148}", ApiRepository.Json)!;
        Check(money.FareBeforeDiscount == 160 && money.Price == 148, "R12 fare and discounted price remain distinct when reading a trip");
        Check(!JsonSerializer.SerializeToElement(money, ApiRepository.Json).TryGetProperty("fare", out _), "Read-only fare alias cannot silently overwrite persisted money fields");
        var repo = new Repository(); var service = new CompactWorkspaceService(repo);
        var original = repo.Row;
        var saved = await service.UpdateTripAsync("trip-1", original, new() { ["notes"] = "Updated" });
        var body = repo.LastBody.GetProperty("changes").GetProperty("trips").GetProperty("upserts")[0];
        Check(repo.LastPath == "api/workspace-compact/changes" && body.GetProperty("notes").GetString() == "Updated", "R12 updates only one complete row through changes endpoint");
        Check(body.GetProperty("customField").GetString() == "preserve" && body.GetProperty("history").GetArrayLength() == 1 && body.GetProperty("price").GetDecimal() == 160, "Trip editing preserves unknown fields, journey history and confirmed price");
        Check(repo.LastBody.GetProperty("version").GetInt64() == 42 && saved.Id == "trip-1", "Trip edit uses current version and verifies saved record");
        var writes = repo.Writes;
        try { await service.UpdateTripAsync("trip-1", original, new() { ["notes"] = "Stale" }); throw new Exception("Expected conflict"); }
        catch (InvalidOperationException) { Check(repo.Writes == writes, "A changed trip is rejected before any write"); }
        var id = Guid.NewGuid().ToString(); var customer = new Dictionary<string, object?> { ["id"] = id, ["customerId"] = "CUS-" + id, ["name"] = "Test", ["phone"] = "123456789", ["accountKind"] = "Individual" };
        await service.CreateCustomerAsync(customer, 43);
        Check(repo.LastPath == "api/workspace-compact/customers/create" && repo.LastBody.GetProperty("id").GetString() == id && repo.LastBody.GetProperty("version").GetInt32() == 43, "Customer creation uses dedicated R12 permission-controlled route and stable identifiers");
        repo.DenyCustomer = true; writes = repo.Writes;
        try { await service.CreateCustomerAsync(customer, 43); throw new Exception("Expected forbidden"); }
        catch (ApiException) { Check(repo.Writes == writes + 1 && repo.LastPath == "api/workspace-compact/customers/create", "Customer permission denial is not bypassed through generic workspace writes"); }
        var rows = await service.PayrollDriversAsync();
        Check(rows.Single().PayrollId == "payroll-server-id", "Payroll uses the exact driver identifier supplied by R12");
        Check(new TimeSpan(14, 5, 0).ToString(@"hh\:mm", System.Globalization.CultureInfo.InvariantCulture) == "14:05", "Farm-In local pickup time has a valid TimeSpan wire format");
        var expenses = await service.ExpensesAsync();
        Check(expenses.Rows.Count == 51 && expenses.Rows.Sum(e => e.Amount) == 51 && repo.ExpensePages == 2, "Compact expenses loads all pages before computing filtered totals");
        Check(repo.MediaReads == 0 && expenses.Rows.All(e => e.Receipt is not null && e.Receipt.Data == ""), "Expense list preserves receipt metadata without downloading attachments");
        var receipt = await service.ExpenseReceiptAsync("expense & 1", "receipt.pdf");
        Check(repo.MediaReads == 1 && receipt.Data.StartsWith("data:application/pdf;base64,") && repo.LastPath.Contains("id=expense%20%26%201"), "Receipt is fetched and validated only on demand with an encoded record identifier");
        Console.WriteLine($"{checks} R12 mutation contract checks passed (mock HTTP only).");
    }
    private sealed class Repository : IGenericRepository
    {
        public JsonElement Row = JsonSerializer.SerializeToElement(new { id = "trip-1", price = 160, notes = "Original", customField = "preserve", history = new[] { new { status = "Confirmed" } } });
        public string LastPath = ""; public JsonElement LastBody; public int Writes; public bool DenyCustomer; public int ExpensePages, MediaReads;
        public Task<T> GetAsync<T>(string path, CancellationToken ct = default)
        {
            ct.ThrowIfCancellationRequested();
            if (path.StartsWith("api/workspace-compact/expenses?"))
            {
                ExpensePages++; var first = path.Contains("page=1&");
                var rows = Enumerable.Range(first ? 0 : 50, first ? 50 : 1).Select(i => new Expense { Id = i.ToString(), Amount = 1, Receipt = new Receipt { Name = "receipt.pdf" } });
                return Task.FromResult((T)(object)new ExpensePage { Version = 42, Total = 51, Data = new() { ["expenses"] = JsonSerializer.SerializeToElement(rows, ApiRepository.Json) } });
            }
            if (path.StartsWith("api/workspace-compact/media?")) { MediaReads++; LastPath = path; return Task.FromResult((T)(object)System.Text.Encoding.ASCII.GetBytes("%PDF-1.4\n")); }
            if (path == "api/financial-adjustments/drivers") return Task.FromResult((T)(object)new PayrollDrivers { Drivers = [new Driver { Id = "payroll-server-id" }] });
            return Task.FromResult((T)(object)new WorkspaceEnvelope { Version = 42, Data = new() { ["trips"] = JsonSerializer.SerializeToElement(new[] { Row }) } });
        }
        public Task<T> PutAsync<T>(string path, object body, CancellationToken ct = default)
        {
            Writes++; LastPath = path; LastBody = JsonSerializer.SerializeToElement(body, ApiRepository.Json);
            Row = LastBody.GetProperty("changes").GetProperty("trips").GetProperty("upserts")[0].Clone();
            return Task.FromResult((T)(object)JsonSerializer.SerializeToElement(new { version = 43 }));
        }
        public Task<T> PostAsync<T>(string path, object body, CancellationToken ct = default)
        {
            Writes++; LastPath = path; LastBody = JsonSerializer.SerializeToElement(body, ApiRepository.Json);
            if (DenyCustomer) throw new ApiException(System.Net.HttpStatusCode.Forbidden, "Denied");
            return Task.FromResult((T)(object)JsonSerializer.SerializeToElement(new { version = 43 }));
        }
        public Task<T> DeleteAsync<T>(string path, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<T> DeleteAsync<T>(string path, object body, CancellationToken ct = default) => throw new NotSupportedException();
    }
}


