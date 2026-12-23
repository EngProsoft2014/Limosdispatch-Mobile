using LimosDispatch.Mobile.ViewModels;
namespace LimosDispatch.Mobile.Pages;

public partial class RidesPage : ContentPage
{
    private readonly RidesViewModel model;

    public RidesPage(RidesViewModel model)
    {
        InitializeComponent();
        BindingContext = this.model = model;
#if IOS
        // IsBusy also covers tab activation, search and realtime reloads. Starting
        // UIRefreshControl for those reloads leaves a pull-down offset on iOS.
        // Only an actual pull gesture should enter the native refreshing state.
        var refresh = ((Grid)Content).Children.OfType<RefreshView>().Single();
        refresh.RemoveBinding(RefreshView.IsRefreshingProperty);
        refresh.RemoveBinding(RefreshView.CommandProperty);
        refresh.Command = new AsyncCommand(async () =>
        {
            try { await LimosDispatch.Core.Helpers.UserFeedback.RunAsync(model.LoadAsync); }
            finally { refresh.IsRefreshing = false; }
        });
#endif
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        model.Subscribe();
        await LimosDispatch.Core.Helpers.UserFeedback.RunAsync(model.LoadAsync);
    }

    protected override void OnDisappearing()
    {
        model.Unsubscribe();
        base.OnDisappearing();
    }
}
