using System.Text.Json;
using LimosDispatch.Core.GenericRepository;
using LimosDispatch.Mobile.ViewModels;

namespace LimosDispatch.Mobile.Pages;

public partial class MorePage : ContentPage
{
    private readonly MoreViewModel model;
    private readonly IGenericRepository api;
    private bool loading;

    public MorePage(MoreViewModel model, IGenericRepository api)
    {
        InitializeComponent();
        BindingContext = this.model = model;
        this.api = api;
        ProfileInitials.Text = string.Concat((model.User?.Name ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries).Take(2).Select(word => word[0])).ToUpperInvariant();
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        if (loading) return;
        loading = true;
        try
        {
            await model.LoadAsync();
            await Task.WhenAll(LoadPhotoAsync(), LoadReviewsAsync());
        }
        finally { loading = false; }
    }

    private async Task LoadPhotoAsync()
    {
        try
        {
            var user = model.User;
            if (user is null) return;
            var profile = await api.GetAsync<JsonElement>("api/auth/me");
            if (profile.TryGetProperty("user", out var nested)) profile = nested;
            var photo = FleetMedia.Preview(profile, "photo");
            if (photo is null && user.IsDriver)
            {
                var drivers = await api.GetAsync<JsonElement>("api/data/drivers");
                var rows = drivers.ValueKind == JsonValueKind.Array ? drivers : drivers.GetProperty("rows");
                var own = rows.EnumerateArray().FirstOrDefault(row =>
                    Matches(row, "accountId", user.Id) ||
                    Matches(row, "id", user.DriverId) ||
                    Matches(row, "trackingId", user.DriverId));
                if (own.ValueKind == JsonValueKind.Object) photo = FleetMedia.Preview(own, "photo");
            }
            ProfilePhoto.Source = photo;
            ProfilePhoto.IsVisible = photo is not null;
            ProfileInitials.IsVisible = photo is null;
        }
        catch { /* The account remains usable when a profile photo is unavailable. */ }
    }

    private static bool Matches(JsonElement row, string key, string? expected) =>
        !string.IsNullOrEmpty(expected) && row.TryGetProperty(key, out var value) &&
        value.ValueKind == JsonValueKind.String && value.GetString() == expected;

    private async Task LoadReviewsAsync()
    {
        if (!model.HasDriverSettings) return;
        try
        {
            var result = await api.GetAsync<JsonElement>("api/driver/reviews?page=1&pageSize=1");
            var count = result.GetProperty("count").GetInt32();
            var average = result.GetProperty("average");
            RatingValue.Text = average.ValueKind == JsonValueKind.Number ? average.GetDecimal().ToString("0.00") + " / 5" : "—";
            ReviewCount.Text = count.ToString();
            ReviewStatus.Text = count == 0 ? "Your reviews will appear after passengers rate completed trips." : "Passenger feedback on your completed trips.";
        }
        catch { ReviewStatus.Text = "Reviews could not be loaded. Tap View customer reviews to retry."; }
    }

    private async void OnPhotoTapped(object? sender, TappedEventArgs e)
    {
        if (ProfilePhoto.Source is { } source)
            await LimosDispatch.Core.Helpers.UserFeedback.RunAsync(() => FleetMedia.OpenPhotoAsync(source));
    }

    private async void OnReviewsClicked(object? sender, EventArgs e) =>
        await LimosDispatch.Core.Helpers.UserFeedback.RunAsync(() => Navigation.PushAsync(new DriverReviewsPage(api)));
}
