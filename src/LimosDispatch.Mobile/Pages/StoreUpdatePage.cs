using Microsoft.Maui.Controls.Shapes;
using LimosDispatch.Core.Helpers;

namespace LimosDispatch.Mobile.Pages;

public sealed class StoreUpdatePage : ContentPage
{
    private bool closing;
    public StoreUpdatePage(StoreRelease release, string? previewLanguage = null)
    {
        var ar = (previewLanguage ?? LocalizationService.Instance.Code) == "ar";
        var es = (previewLanguage ?? LocalizationService.Instance.Code) == "es";
        BackgroundColor = Color.FromArgb("#B308141E");
        Shell.SetNavBarIsVisible(this, false);
        var stack = new VerticalStackLayout { Spacing = 16, FlowDirection = ar ? FlowDirection.RightToLeft : FlowDirection.LeftToRight };
        stack.Add(new Border { BackgroundColor = Color.FromArgb("#111D28"), StrokeThickness = 0, StrokeShape = new RoundRectangle { CornerRadius = 18 }, Padding = new Thickness(24, 20), Content = new Image { Source = "brand_logo.png", HeightRequest = 42 } });
        stack.Add(new Label { Text = ar ? "نسخة جديدة متاحة" : es ? "Nueva versión disponible" : "A new version is available", FontSize = 23, FontAttributes = FontAttributes.Bold, HorizontalTextAlignment = TextAlignment.Center });
        stack.Add(new Label { Text = ar ? "حدّث LimosDispatch للحصول على آخر التحسينات. يمكنك التحديث الآن أو المتابعة لاحقًا." : es ? "Actualiza LimosDispatch para obtener las últimas mejoras. Puedes actualizar ahora o continuar más tarde." : "Update LimosDispatch for the latest improvements. Update now or continue for now.", FontSize = 14, HorizontalTextAlignment = TextAlignment.Center });
        if (!string.IsNullOrEmpty(release.Version)) stack.Add(new Label { Text = (ar ? "الإصدار " : es ? "Versión " : "Version ") + release.Version, TextColor = Color.FromArgb("#9D8045"), HorizontalTextAlignment = TextAlignment.Center });
        var later = new Button { Text = ar ? "لاحقًا" : es ? "Más tarde" : "Later", Style = (Style)Application.Current!.Resources["Secondary"] };
        var update = new Button { Text = ar ? "تحديث" : es ? "Actualizar" : "Update" };
        later.Clicked += async (_, _) => await CloseAsync();
        update.Clicked += async (_, _) =>
        {
            if (closing) return;
            update.IsEnabled = false;
            try
            {
                await Browser.Default.OpenAsync(release.StoreUrl, BrowserLaunchMode.External);
                await CloseAsync();
            }
            catch (Exception ex) { await UserFeedback.ReportAsync(ex); }
            finally { update.IsEnabled = true; }
        };
        var actions = new Grid { ColumnDefinitions = [new(GridLength.Star), new(GridLength.Star)], ColumnSpacing = 10 };
        actions.Add(later); actions.Add(update, 1); stack.Add(actions);
        var panel = new Border { Content = stack, Padding = 24, Margin = 20, StrokeThickness = 0, StrokeShape = new RoundRectangle { CornerRadius = 26 }, MaximumWidthRequest = 420, VerticalOptions = LayoutOptions.Center };
        panel.SetDynamicResource(BackgroundColorProperty, "Surface");
        Content = new Grid { Children = { panel } };
    }
    private async Task CloseAsync()
    {
        if (closing) return;
        closing = true;
        try { await Navigation.PopModalAsync(false); }
        finally { closing = false; }
    }
}

