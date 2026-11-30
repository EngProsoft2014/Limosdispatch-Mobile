using LimosDispatch.Mobile.Controls;
namespace LimosDispatch.Mobile.Pages;

public sealed partial class MoreMenuPage : ContentPage
{
    private readonly NavigationService navigation;
    private readonly ViewModels.MoreViewModel viewModel;
    public MoreMenuPage(NavigationService nav, ViewModels.MoreViewModel model, MileageWorkflow mileage, FinanceService finance, LimosDispatch.Core.GenericRepository.IGenericRepository api)
    {
        InitializeComponent();
        navigation = nav; viewModel = model; this.mileage = mileage; this.finance = finance; this.api = api; BuildMenu();
    }
    private readonly MileageWorkflow mileage;
    private readonly FinanceService finance;
    private readonly LimosDispatch.Core.GenericRepository.IGenericRepository api;
    private void BuildMenu()
    {
        var nav = navigation; var model = viewModel; MenuRows.Clear();
        Title = LocalizationService.Text("More");
        SetDynamicResource(BackgroundColorProperty, "Canvas");
        Shell.SetTitleView(this, new CenteredBrandHeader { Title = LocalizationService.Text("More") });
        var stack = MenuRows;
        var caption = new Label { Text = LocalizationService.Text("YOUR WORKSPACE"), FontSize = 11, Margin = new Thickness(0, 8, 0, 4) };
        caption.SetDynamicResource(Label.TextColorProperty, "AccentText"); stack.Add(caption);
        AddRow("account_menu.png", "Account", "Your profile, preferences and sign out", () => nav.PushAsync<MorePage>());
        var themePicker = new ChoicePicker { Title = LocalizationService.Text("App theme"), BindingContext = model, ItemsSource = model.Themes };
        themePicker.SetBinding(ChoicePicker.SelectedItemProperty, nameof(model.SelectedTheme));
        AddRow("theme_menu.png", "Theme", "Choose the appearance that suits you", themePicker.OpenAsync);
        var languagePicker = new ChoicePicker { Title = LocalizationService.Text("Language"), ItemsSource = model.Languages, DisplayMember = "Name", BindingContext = model };
        languagePicker.SetBinding(ChoicePicker.SelectedItemProperty, nameof(model.SelectedLanguage));
        AddRow("language.png", "Language", "Choose your preferred language", async () => { await languagePicker.OpenAsync(); BuildMenu(); });
        if (model.User?.IsDriver == true) AddRow("account_menu.png", "Customer reviews", "Your rating and passenger feedback", () => Navigation.PushAsync(new DriverReviewsPage(api)));
        if(model.HasDriverSettings)AddRow("sync_menu.png", "Synchronization", "Pending journeys and location uploads", () => nav.PushAsync<SynchronizationPage>());
        if (model.User is { } user && (user.CanDispatch || user.IsDriver))
            AddRow("mileage_menu.png", "Mileage", "Odometer readings and mileage history", () => nav.PushAsync<MileageReportPage>());
        if (model.User?.Can("Customers") == true && model.User.CanDispatch) AddRow("chauffeurs_menu.png", "Customers", "Individual customers and company accounts", () => Navigation.PushAsync(new CustomersPage(finance, api, Handler!.MauiContext!.Services.GetRequiredService<AuthService>())));
        if (model.User?.IsAdmin == true)
        {
            AddRow("vehicles_menu.png", "Vehicles", "View, add and edit vehicles", () => Navigation.PushAsync(new FleetDirectoryPage(finance, api, true)));
            AddRow("chauffeurs_menu.png", "Chauffeurs", "View, add and edit chauffeurs", () => Navigation.PushAsync(new FleetDirectoryPage(finance, api, false)));
        }
        if (model.HasDriverSettings)
        {
            var actions = new Grid { ColumnDefinitions = [new(GridLength.Star), new(GridLength.Star)], ColumnSpacing = 8 };
            actions.Add(MileageAction("Mileage check-in", false));
            actions.Add(MileageAction("Mileage check-out", true), 1);
            stack.Add(actions);
        }
        Button MileageAction(string label, bool checkout) => new()
        {
            Text = LocalizationService.Text(label),
            Command = new AsyncCommand(() => LimosDispatch.Core.Helpers.UserFeedback.RunAsync(() => mileage.OpenAsync(checkout)))
        };

        var signOut = new Button { Text = LocalizationService.Text("Sign out"), Command = model.LogoutCommand, Margin = new Thickness(0, 8, 0, 0), HeightRequest = 44 };
        signOut.SetDynamicResource(Button.BackgroundColorProperty, "Surface");
        signOut.SetDynamicResource(Button.TextColorProperty, "AccentText");
        stack.Add(signOut);
        stack.Add(new Label { Text = $"LimosDispatch · {AppInfo.Current.VersionString}", FontSize = 12, Margin = new Thickness(4, 12) });
        void AddRow(string icon, string title, string subtitle, Func<Task> action)
        {
            var grid = new Grid { ColumnDefinitions = [new ColumnDefinition(44), new ColumnDefinition(GridLength.Star)], ColumnSpacing = 12, Padding = 4 };
            grid.Add(new Image { Source = icon, HeightRequest = 25, WidthRequest = 25 });
            var texts = new VerticalStackLayout { Spacing = 5, VerticalOptions = LayoutOptions.Center };
            texts.Add(new Label { Text = LocalizationService.Text(title), FontSize = 16, FontFamily = LocalizationService.Instance.Code == "ar" ? "ElMessiriBold" : "OpenSansSemibold" });
            var detail = new Label { Text = LocalizationService.Text(subtitle), FontSize = 12 }; detail.SetDynamicResource(Label.TextColorProperty, "Muted"); texts.Add(detail);
            grid.Add(texts, 1);
            grid.InputTransparent = true;
            var card = new Border { Content = grid, MinimumHeightRequest = 80 };
            var tap = new TapGestureRecognizer { Command = new AsyncCommand(action) }; card.GestureRecognizers.Add(tap);
            SemanticProperties.SetDescription(card, title); stack.Add(card);
        }
    }
}
