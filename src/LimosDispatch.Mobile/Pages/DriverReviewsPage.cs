using System.Text.Json;
using LimosDispatch.Core.GenericRepository;

namespace LimosDispatch.Mobile.Pages;

public sealed class DriverReviewsPage : ContentPage
{
    private readonly IGenericRepository api;
    private readonly VerticalStackLayout reviews = new() { Spacing = 12 };
    private readonly Label average = new() { FontSize = 30, FontAttributes = FontAttributes.Bold };
    private readonly Label count = new() { FontSize = 30, FontAttributes = FontAttributes.Bold };
    private readonly VerticalStackLayout distribution = new() { Spacing = 8 };
    private readonly Button more = new() { Text = "Load more" };
    private readonly ActivityIndicator loading = new() { IsVisible = false };
    private int page = 1;
    private bool busy, loaded;

    public DriverReviewsPage(IGenericRepository api)
    {
        this.api = api;
        Title = "Customer reviews";
        Shell.SetTitleView(this, new Controls.CenteredBrandHeader());
        this.SetDynamicResource(BackgroundColorProperty, "Canvas");
        var cards = new Grid { ColumnDefinitions = [new(GridLength.Star), new(GridLength.Star)], ColumnSpacing = 12 };
        cards.Add(Summary("★  Customer rating", average));
        cards.Add(Summary("Reviews received", count), 1);
        more.Clicked += async (_, _) => await LoadAsync();
        Content = new ScrollView { Content = new VerticalStackLayout
        {
            Padding = 16, Spacing = 16,
            Children = { new Label { Text = Title, FontSize = 24, FontAttributes = FontAttributes.Bold }, cards, new Border { Padding = 16, Content = distribution }, loading, reviews, more }
        }};
    }

    private static Border Summary(string title, Label value)
    {
        var card = new Border { Padding = 16, Content = new VerticalStackLayout
        {
            Spacing = 8, Children = { new Label { Text = title, FontSize = 13 }, value }
        }};
        card.SetDynamicResource(BackgroundColorProperty, "Surface");
        return card;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        if (!loaded) await LoadAsync();
    }

    private async Task LoadAsync()
    {
        if (busy) return;
        busy = true;
        loading.IsVisible = loading.IsRunning = true;
        more.IsEnabled = false;
        try
        {
            var response = await api.GetAsync<JsonElement>($"api/driver/reviews?page={page}&pageSize=20");
            var total = response.GetProperty("count").GetInt32();
            var rating = response.GetProperty("average");
            average.Text = rating.ValueKind == JsonValueKind.Number ? rating.GetDecimal().ToString("0.00") + " / 5" : "—";
            count.Text = total.ToString();
            var stars = new int[6];
            foreach (var item in response.GetProperty("distribution").EnumerateArray())
            {
                var star = item.GetProperty("rating").GetInt32();
                if (star is >= 1 and <= 5) stars[star] = item.GetProperty("count").GetInt32();
            }
            distribution.Clear();
            for (var star = 5; star >= 1; star--)
            {
                var row = new Grid { ColumnDefinitions = [new(34), new(GridLength.Star), new(28)], ColumnSpacing = 10 };
                row.Add(new Label { Text = $"{star} ★", FontSize = 12, VerticalOptions = LayoutOptions.Center });
                row.Add(new ProgressBar { Progress = total == 0 ? 0 : (double)stars[star] / total, ProgressColor = Color.FromArgb("#B99B62"), VerticalOptions = LayoutOptions.Center }, 1);
                row.Add(new Label { Text = stars[star].ToString(), FontSize = 12, HorizontalTextAlignment = TextAlignment.End }, 2);
                distribution.Add(row);
            }
            foreach (var item in response.GetProperty("items").EnumerateArray())
            {
                var body = new VerticalStackLayout { Spacing = 10 };
                body.Add(new Label { Text = new string('★', item.GetProperty("rating").GetInt32()), FontSize = 17, TextColor = Color.FromArgb("#B99B62") });
                if (item.TryGetProperty("comment", out var comment) && comment.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(comment.GetString()))
                    body.Add(new Label { Text = comment.GetString(), FontSize = 15, LineHeight = 1.2 });
                if (item.TryGetProperty("submittedAt", out var submitted) && DateTimeOffset.TryParse(submitted.GetString(), out var date))
                    { var stamp = new Label { Text = date.ToLocalTime().ToString("dd MMM yyyy · h:mm tt"), FontSize = 11 }; stamp.SetDynamicResource(Label.TextColorProperty, "Muted"); body.Add(stamp); }
                reviews.Add(new Border { Padding = 16, Content = body });
            }
            if (total == 0 && !loaded) reviews.Add(new Label { Text = "Your customer reviews will appear here after completed trips." });
            more.IsVisible = page < response.GetProperty("totalPages").GetInt32();
            page++;
            loaded = true;
        }
        catch (Exception ex) { await LimosDispatch.Core.Helpers.UserFeedback.ReportAsync(ex); }
        finally { busy = false; loading.IsVisible = loading.IsRunning = false; more.IsEnabled = true; }
    }
}
