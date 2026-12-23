using System.Collections.ObjectModel;
using System.Windows.Input;
using LimosDispatch.Mobile.Pages;
namespace LimosDispatch.Mobile.ViewModels;
public sealed class RidesViewModel : BaseViewModel
{
    private readonly DispatchService dispatch;
    private readonly AuthService auth;
    private readonly NavigationService nav;
    private readonly TrackingService tracking;private readonly OfflineSyncService offline;
    private readonly RealtimeService realtime;
    private List<Trip> all = [];
    private string search = "", filter = "Upcoming";
    private bool personal;
    private readonly FinanceService finance;
    private readonly CompactWorkspaceService compact;
    private CancellationTokenSource? pageRequest;
    private CancellationTokenSource? searchDelay;
    private int generation, pageNumber, total;
    private bool subscribed, ownDriverResolved;
    public bool HasMore => IsDispatcher && pageNumber * 50 < total;
    public string PageSummary => IsDispatcher ? $"{all.Count} / {total}" : "";
    public AsyncCommand LoadMoreCommand { get; }
    private string ownDriverId = "";
    public ObservableCollection<Trip> Trips { get; } = [];
    public bool IsUpcoming => Filter == "Upcoming";
    public bool IsPast => Filter == "Past";
    public ICommand UpcomingCommand { get; }
    public ICommand PastCommand { get; }
    public string Search { get => search; set { if (Set(ref search, value)) { if (IsDispatcher) _ = SearchAsync(); else Apply(); } } }
    public string Filter { get => filter; set { if (Set(ref filter, value)) { Raise(nameof(IsUpcoming)); Raise(nameof(IsPast)); if (IsDispatcher) _ = FetchPageAsync(false); else Apply(); } } }
    public bool IsDispatcher => auth.User?.CanDispatch == true;
    public bool CanCreate => auth.User?.CanCreateTrip == true;
    public bool CanSwitchMode => IsDispatcher && !string.IsNullOrWhiteSpace(ownDriverId);
    public bool Personal { get => personal; set { if (Set(ref personal, value)) Apply(); } }
    public string Heading => IsDispatcher ? "Dispatch overview" : "My rides";
    public string Name => auth.User?.Name ?? "";
    public string Summary => $"{all.Count(t => t.IsActive)} active آ· {all.Count(t => t.Status == "Unassigned")} unassigned";
    public ICommand OpenTripCommand { get; }
    public AsyncCommand NewTripCommand { get; }
    public AsyncCommand AccountCommand { get; }
    public RidesViewModel(DispatchService dispatch, AuthService auth, NavigationService nav, TrackingService tracking, RealtimeService realtime,OfflineSyncService offline, FinanceService finance, CompactWorkspaceService compact)
    {
        this.finance = finance; this.compact = compact;
        LoadMoreCommand = new(() => FetchPageAsync(true));
        this.offline=offline;this.dispatch = dispatch; this.auth = auth; this.nav = nav; this.tracking = tracking; this.realtime = realtime;
        UpcomingCommand = new Command(() => Filter = "Upcoming"); PastCommand = new Command(() => Filter = "Past");
        RefreshCommand = new(LoadAsync); NewTripCommand = new(() => Run(() => nav.PushAsync<CreateRidePage>()));
        AccountCommand = new(() => Run(() => nav.PushAsync<MorePage>()));
        OpenTripCommand = new Command<Trip>(t => { if (t is not null) _ = Run(() => nav.OpenTripAsync(t)); });
    }
    public void Subscribe() { if (subscribed) return; subscribed = true; realtime.TripsChanged += OnChanged; }
    public void Unsubscribe() { subscribed = false; realtime.TripsChanged -= OnChanged; pageRequest?.Cancel(); searchDelay?.Cancel(); generation++; IsBusy = false; }
    private void OnChanged() => MainThread.BeginInvokeOnMainThread(async () => await LoadAsync());
    public override Task LoadAsync() => IsBusy ? Task.CompletedTask : IsDispatcher ? FetchPageAsync(false) : LoadDriverAsync();
    private Task LoadDriverAsync() => Run(async () =>
    {
        await offline.OverlayAsync(all);Apply();
        ownDriverId = auth.User?.DriverId ?? "";
        if (IsDispatcher && auth.User is { } user)
        {
            var workspace = await compact.ModulesAsync("drivers");
            var matches = FinanceService.Read(workspace, "drivers", new List<System.Text.Json.JsonElement>())
                .Where(row => row.TryGetProperty("accountId", out var account) &&
                    account.ValueKind == System.Text.Json.JsonValueKind.String &&
                    account.GetString() == user.Id).ToList();
            if (matches.Count == 1)
            {
                var row = matches[0];
                ownDriverId = row.TryGetProperty("trackingId", out var trackingId) &&
                    trackingId.ValueKind == System.Text.Json.JsonValueKind.String &&
                    !string.IsNullOrWhiteSpace(trackingId.GetString())
                    ? trackingId.GetString()! : FinanceService.Id(row);
            }
        }
        Raise(nameof(CanSwitchMode));
        var response = await dispatch.TripsAsync(IsDispatcher ? false : Personal); all = response.Trips;await offline.OverlayAsync(all);
        Apply(); Raise(nameof(Summary));
        var driverId = auth.User?.IsDriver == true ? auth.User.DriverId : null;
        if (!string.IsNullOrWhiteSpace(driverId))
            foreach (var trip in all)
            {
                if (trip.DriverId == driverId && trip.IsActive && !tracking.IsTracking(trip.Id) && !await offline.EndedAsync(trip.Id))
                    await LimosDispatch.Core.Helpers.UserFeedback.RunAsync(() => tracking.StartAsync(trip.Id));
                else if ((trip.DriverId != driverId || !trip.IsActive) && tracking.IsTracking(trip.Id))
                    await tracking.StopAsync(trip.Id, discard: true);
            }
    });
    private async Task SearchAsync()
    {
        searchDelay?.Cancel(); searchDelay?.Dispose(); searchDelay = new();
        var ct = searchDelay.Token;
        try { await Task.Delay(350, ct); if (subscribed) await FetchPageAsync(false); }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
    }
    private async Task FetchPageAsync(bool more)
    {
        if (more && (IsBusy || !HasMore)) return;
        pageRequest?.Cancel(); pageRequest?.Dispose(); pageRequest = new();
        var ct = pageRequest.Token; var ticket = ++generation;
        IsBusy = true; Error = "";
        try
        {
            var result = await compact.ReservationsAsync(more ? pageNumber + 1 : 1, Filter, Search, ct);
            ct.ThrowIfCancellationRequested();
            if (ticket != generation) return;
            var incoming = result.Trips;
            if (!more || result.Page <= pageNumber) all = incoming;
            else all = all.Concat(incoming).DistinctBy(trip => trip.Id).ToList();
            pageNumber = result.Page; total = result.Total;
            ownDriverId = auth.User?.DriverId ?? ownDriverId;
            if (!ownDriverResolved)
            {
                try
                {
                    var profiles = await compact.ModulesAsync("drivers", ct); ct.ThrowIfCancellationRequested();
                    var matches = FinanceService.Read(profiles, "drivers", new List<System.Text.Json.JsonElement>()).Where(row => row.TryGetProperty("accountId", out var account) && account.ValueKind == System.Text.Json.JsonValueKind.String && account.GetString() == auth.User?.Id).ToList();
                    if (matches.Count == 1) ownDriverId = matches[0].TryGetProperty("trackingId", out var trackingId) && !string.IsNullOrWhiteSpace(trackingId.GetString()) ? trackingId.GetString()! : FinanceService.Id(matches[0]);
                    ownDriverResolved = true;
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
                catch (Exception) { /* An optional own-driver lookup must not hide the company list. */ }
            }
            if (string.IsNullOrWhiteSpace(ownDriverId))
            {
                var own = all.FirstOrDefault(trip => !string.IsNullOrWhiteSpace(trip.DriverId) && trip.DriverId == auth.User?.Id);
                if (own is not null) ownDriverId = own.DriverId;
            }
            Apply(); Raise(nameof(HasMore)); Raise(nameof(PageSummary)); Raise(nameof(CanSwitchMode)); Raise(nameof(Summary));
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        catch (Exception ex)
        {
#if DEBUG
            var json = ex as System.Text.Json.JsonException ?? ex.InnerException as System.Text.Json.JsonException;
            var path = System.Text.RegularExpressions.Regex.Replace(json?.Path ?? "", @"[^A-Za-z0-9_.$\[\]]", "");
            System.Diagnostics.Debug.WriteLine($"[RidesRead] period={Filter} type={ex.GetType().Name} jsonPath={path}");
#endif
            if (ticket == generation) Error = LimosDispatch.Core.Helpers.UserFeedback.Message(ex);
        }
        finally { if (ticket == generation) IsBusy = false; }
    }
    private void Apply()
    {
        var now = DateTimeOffset.UtcNow;
        var list = all.Where(t => !Personal || !IsDispatcher || t.DriverId == ownDriverId)
            .Where(t => IsDispatcher || IsPastReservation(t, now) == IsPast)
            .Where(t => IsDispatcher || string.IsNullOrWhiteSpace(Search) || $"{t.Name} {t.Id} {t.From} {t.To} {t.DriverName}".Contains(Search, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(t => IsDispatcher ? 0 : PickupTime(t));
        var desired = list.ToList();
        var ids = desired.Select(t => t.Id).ToHashSet();
        for (var i = Trips.Count - 1; i >= 0; i--) if (!ids.Contains(Trips[i].Id)) Trips.RemoveAt(i);
        for (var i = 0; i < desired.Count; i++)
        {
            var value = desired[i];
            var existing = Trips.Select((t, index) => (t, index)).FirstOrDefault(x => x.t.Id == value.Id);
            if (existing.t is null) Trips.Insert(i, value);
            else
            {
                if (existing.index != i) Trips.Move(existing.index, i);
                var old = Trips[i];
                if ((old.Status, old.Name, old.Schedule, old.Route, old.DriverName, old.Vehicle, old.People, old.Service, old.TripType, old.FareInCompanyName) !=
                    (value.Status, value.Name, value.Schedule, value.Route, value.DriverName, value.Vehicle, value.People, value.Service, value.TripType, value.FareInCompanyName)) Trips[i] = value;
            }
        }
    }
    private bool IsPastReservation(Trip trip, DateTimeOffset now)
    {
        if (LimosDispatch.Core.Helpers.ScreenRules.IsDriverPast(trip)) return true;
        if (trip.IsActive) return false;
        return PickupTime(trip) is var pickup && pickup > 0 && pickup < now.ToUnixTimeMilliseconds();
    }
    private static long PickupTime(Trip trip)
    {
        var pickup = trip.PickupAt;
        if (pickup <= 0 && DateTime.TryParseExact(trip.Date, "yyyy-MM-dd",
            System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var date)
            && TimeSpan.TryParse(trip.Time, System.Globalization.CultureInfo.InvariantCulture, out var time))
        {
            try { pickup = LimosDispatch.Core.Helpers.TripWorkflow.PickupUnix(date, time, trip.Timezone); }
            catch (Exception ex) when (ex is TimeZoneNotFoundException or InvalidTimeZoneException or InvalidOperationException) { return 0; }
        }
        return pickup;
    }
}





