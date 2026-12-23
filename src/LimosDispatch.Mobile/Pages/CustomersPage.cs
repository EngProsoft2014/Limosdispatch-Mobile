using System.Text.Json;
using LimosDispatch.Core.GenericRepository;
using LimosDispatch.Core.Helpers;
using LimosDispatch.Mobile.Controls;

namespace LimosDispatch.Mobile.Pages;

internal sealed class CustomerEditorPage : ContentPage
{
    private readonly Dictionary<string, Entry> entries = [];
    private readonly ChoicePicker kind;
    private bool saving;
    private readonly ChoicePicker referral = new() { Title = "How did you hear about us?" };
    private readonly ChoicePicker discountChoice = new() { Title = "Automatic invoice discount", DisplayMember = "Label" };
    private sealed record DiscountOption(string Id, string Label, decimal Percentage);
    private readonly string requestId = "CUS-" + Guid.NewGuid();
    private readonly string recordId = Guid.NewGuid().ToString();

    public CustomerEditorPage(IGenericRepository api, FinanceService finance, JsonElement? original, Func<Passenger, Task> saved)
    {
        Title = original is null ? "Add customer" : "Edit customer";
        var form = new VerticalStackLayout { Padding = 16, Spacing = 12 };
        form.Add(new Label { Text = Title, FontSize = 24, FontAttributes = FontAttributes.Bold });
        kind = new ChoicePicker { Title = "Account category", ItemsSource = new[] { "Individual", "Company" }, SelectedItem = Read(original, "accountKind") is "Company" || Read(original, "type") == "Corporate" ? "Company" : "Individual" };
        form.Add(new Label { Text = "Account category" });
        form.Add(new Border { Style = (Style)Application.Current!.Resources["Field"], Content = kind });
        Add("name", "Name *");
        Add("email", "Email (optional)", Keyboard.Email);
        Add("phone", "Phone *", Keyboard.Telephone);
        form.Add(new Label { Text = "Address (optional)", FontSize = 13 });
        var address = new Entry { Text = Read(original, "address"), IsReadOnly = true, Placeholder = "Search address", VerticalTextAlignment = TextAlignment.Center };
        entries["address"] = address;
        var addressGrid = new Grid { ColumnDefinitions = [new(GridLength.Star), new(44)] };
        addressGrid.Add(address);
        var addressSearch = new ImageButton { Source = "search_location.png", BackgroundColor = Colors.Transparent, WidthRequest = 44, HeightRequest = 44, Padding = 12 };
        addressSearch.Clicked += async (_, _) => await UserFeedback.RunAsync(async () =>
        {
            var nav = Handler!.MauiContext!.Services.GetRequiredService<NavigationService>();
            var result = await nav.SelectAddressAsync("Customer address");
            if (result is not null) address.Text = result.Address;
        });
        addressGrid.Add(addressSearch, 1);
        form.Add(new Border { Style = (Style)Application.Current!.Resources["Field"], Content = addressGrid });
        form.Add(new Label { Text = "How did you hear about us? (optional)", FontSize = 13 });
        form.Add(new Border { Style = (Style)Application.Current.Resources["Field"], Content = referral });
        var addSource = new Button { Text = "+ Add source", HorizontalOptions = LayoutOptions.Start, Style = (Style)Application.Current.Resources["Secondary"], FontSize = 12, HeightRequest = 36, MinimumHeightRequest = 36, Padding = new Thickness(12, 0) };
        addSource.Clicked += async (_, _) =>
        {
            if (saving) return;
            var value = await DisplayPromptAsync("Customer source", "Source name", maxLength: 100);
            if (string.IsNullOrWhiteSpace(value)) return;
            var name = value.Trim();
            addSource.IsEnabled = false;
            saving = true;
            try
            {
                finance.Demand("Customers", "Add");
                await api.PostAsync<JsonElement>("api/directories/customerSources", new { oldName = (string?)null, name, status = "Active" });
                var fresh = await finance.WorkspaceAsync();
                var names = FinanceService.Read(fresh, "customerSources", new List<string>());
                var confirmed = names.FirstOrDefault(source => source.Equals(name, StringComparison.OrdinalIgnoreCase));
                if (confirmed is null) throw new InvalidOperationException("The source could not be confirmed after saving. Refresh before retrying.");
                var current = referral.SelectedItem as string;
                var available = names.Where(source => SourceIsActive(fresh, source) || source == current)
                    .Distinct(StringComparer.OrdinalIgnoreCase).Order().ToList();
                referral.ItemsSource = available;
                referral.SelectedItem = confirmed;
            }
            catch (Exception ex) { await UserFeedback.ReportAsync(ex); }
            finally { saving = false; addSource.IsEnabled = true; }
        };
        form.Add(addSource);
        form.Add(new Label { Text = "Automatic invoice discount (optional)", FontSize = 13 });
        form.Add(new Border { Style = (Style)Application.Current.Resources["Field"], Content = discountChoice });
        var billing = new VerticalStackLayout { Spacing = 10 };
        billing.Add(new Label { Text = "Corporate billing", FontSize = 20, FontAttributes = FontAttributes.Bold });
        Add("billingEmail", "Billing email (optional)", Keyboard.Email, billing);
        Add("limit", "Credit limit (optional)", Keyboard.Numeric, billing);
        var billingCard = new Border { Content = billing, IsVisible = (string?)kind.SelectedItem == "Company" };
        kind.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(ChoicePicker.SelectedItem)) billingCard.IsVisible = (string?)kind.SelectedItem == "Company"; };
        form.Add(billingCard);
        var error = new Label { TextColor = Colors.Firebrick, IsVisible = false };
        form.Add(error);
        var choicesLoaded = false;
        Appearing += async (_, _) =>
        {
            if (choicesLoaded) return;
            try
            {
                var workspace = await finance.WorkspaceAsync();
                var sources = FinanceService.Read(workspace, "customerSources", new List<string>());
                var selectedSource = Read(original, "referralSource");
                referral.ItemsSource = sources.Where(source => SourceIsActive(workspace, source) || source == selectedSource)
                    .Append(selectedSource).Where(source => !string.IsNullOrWhiteSpace(source)).Distinct().Order().ToList();
                referral.SelectedItem = selectedSource;
                var discounts = new List<DiscountOption> { new("", "No discount", 0) };
                foreach (var row in FinanceService.Read(workspace, "customerDiscounts", new List<JsonElement>()))
                {
                    var id = Read(row, "id");
                    if (Read(row, "active").Equals("False", StringComparison.OrdinalIgnoreCase) && id != Read(original, "discountId")) continue;
                    decimal.TryParse(Read(row, "value"), System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out var amount);
                    discounts.Add(new(id, Read(row, "name") + " · " + amount + (Read(row, "kind") == "Fixed amount" ? "" : "%"), Read(row, "kind") == "Percentage" && !Read(row, "active").Equals("False", StringComparison.OrdinalIgnoreCase) ? amount : 0));
                }
                discountChoice.ItemsSource = discounts;
                discountChoice.SelectedItem = discounts.FirstOrDefault(option => option.Id == Read(original, "discountId")) ?? discounts[0];
                choicesLoaded = true;
            }
            catch (Exception ex) { error.Text = UserFeedback.Message(ex); error.IsVisible = true; }
        };
        var save = new Button { Text = "Save customer" };
        save.Clicked += async (_, _) =>
        {
            if (saving) return;
            saving = true; save.IsEnabled = false; error.IsVisible = false;
            try
            {
                finance.Demand("Customers", original is null ? "Add" : "Edit");
                var validation = new[] { InputValidation.NameError(entries["name"].Text), InputValidation.PhoneError(entries["phone"].Text), InputValidation.EmailError(entries["email"].Text), InputValidation.EmailError(entries["billingEmail"].Text) }.FirstOrDefault(value => !string.IsNullOrEmpty(value));
                if (validation is not null) throw new InvalidOperationException(validation);
                if (!choicesLoaded) throw new InvalidOperationException("Customer options are still loading. Please try again.");
                var workspace = await new CompactWorkspaceService(api).ModulesAsync("customers");
                var rows = FinanceService.Read(workspace, "customers", new List<JsonElement>());
                var id = original is null ? requestId : Read(original, "customerId");
                var index = rows.FindIndex(row => Read(row, "customerId") == id);
                if (original is not null && (index < 0 || !FinanceService.Equal(rows[index], original.Value))) throw new InvalidOperationException("This customer changed on the server. Reopen it before saving.");
                var record = original is null ? new Dictionary<string, object?>() : original.Value.Deserialize<Dictionary<string, object?>>(ApiRepository.Json)!;
                foreach (var entry in entries) record[entry.Key] = entry.Value.Text?.Trim() ?? "";
                record["customerId"] = id;
                record["accountKind"] = kind.SelectedItem;
                record["type"] = (string?)kind.SelectedItem == "Company" ? "Corporate" : "Individual";
                record["referralSource"] = referral.SelectedItem as string ?? "";
                var discount = (DiscountOption)discountChoice.SelectedItem!;
                record["discountId"] = discount.Id;
                record["discount"] = discount.Percentage;
                if (!decimal.TryParse(entries["limit"].Text, System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out var limit))
                {
                    if (!string.IsNullOrWhiteSpace(entries["limit"].Text)) throw new InvalidOperationException("Enter a valid credit limit.");
                    limit = 0;
                }
                if (limit < 0) throw new InvalidOperationException("Credit limit cannot be negative.");
                record["limit"] = limit;
                var compact = new CompactWorkspaceService(api);
                if (original is null)
                {
                    // A retry reuses the same IDs and reconciles an already-created customer.
                    if (index < 0)
                    {
                        await compact.CanCreateCustomerAsync();
                        record["id"] = recordId;
                        await compact.CreateCustomerAsync(record, workspace.Version);
                    }
                }
                else
                {
                    await compact.SaveRowAsync("customers", record, workspace.Version, Title);
                }
                var current = FinanceService.Read(await compact.ModulesAsync("customers"), "customers", new List<JsonElement>());
                var confirmed = current.Single(row => Read(row, "customerId") == id);
                var customer = confirmed.Deserialize<Passenger>(ApiRepository.Json)!;
                await Navigation.PopModalAsync();
                await saved(customer);
            }
            catch (Exception ex) { error.Text = UserFeedback.Message(ex); error.IsVisible = true; }
            finally { saving = false; save.IsEnabled = true; }
        };
        var cancel = new Button { Text = "Cancel", Style = (Style)Application.Current!.Resources["Secondary"] };
        cancel.Clicked += async (_, _) => { if (!saving) await Navigation.PopModalAsync(); };
        var actions = new Grid { ColumnDefinitions = [new(GridLength.Star), new(GridLength.Star)], ColumnSpacing = 10, Padding = new Thickness(16, 12) };
        actions.SetDynamicResource(BackgroundColorProperty, "Surface");
        actions.Add(cancel);
        actions.Add(save, 1);
        this.SetDynamicResource(BackgroundColorProperty, "Canvas");
        var header = new Grid { ColumnDefinitions = [new(44), new(GridLength.Star), new(44)], Padding = new Thickness(12, 6), HeightRequest = 56 };
        header.SetDynamicResource(BackgroundColorProperty, "Navy");
        var back = new ImageButton { Source = "account_back.png", WidthRequest = 44, HeightRequest = 44, Padding = 10, BackgroundColor = Colors.Transparent };
        SemanticProperties.SetDescription(back, "Back");
        back.Clicked += async (_, _) => { if (!saving) await Navigation.PopModalAsync(); };
        header.Add(back);
        header.Add(new Image { Source = "brand_logo.png", HeightRequest = 34, Aspect = Aspect.AspectFit }, 1);
        var layout = new Grid { RowDefinitions = [new(GridLength.Auto), new(GridLength.Star), new(GridLength.Auto)] };
        layout.Add(header);
        layout.Add(new ScrollView { Content = form }, 0, 1);
        layout.Add(actions, 0, 2);
        Content = layout;

        void Add(string key, string label, Keyboard? keyboard = null, VerticalStackLayout? parent = null)
        {
            parent ??= form;
            parent.Add(new Label { Text = label, FontSize = 13 });
            var input = new Entry { Text = Read(original, key), Keyboard = keyboard ?? Keyboard.Default };
            if (key is "limit" or "discount" && decimal.TryParse(input.Text, out var number) && number == 0) input.Text = "";
            entries[key] = input;
            parent.Add(new Border { Style = (Style)Application.Current!.Resources["Field"], Content = input });
        }
    }

    private static bool SourceIsActive(WorkspaceEnvelope workspace, string name)
    {
        if (!workspace.Data.TryGetValue("directoryStates", out var states) ||
            !states.TryGetProperty("customerSources", out var sources) ||
            !sources.TryGetProperty(name, out var status)) return true;
        return !string.Equals(status.GetString(), "InActive", StringComparison.OrdinalIgnoreCase);
    }
    internal static string Read(JsonElement? row, string key) => row is { ValueKind: JsonValueKind.Object } value && value.TryGetProperty(key, out var field) ? field.ValueKind == JsonValueKind.String ? field.GetString() ?? "" : field.ToString() : "";
    protected override bool OnBackButtonPressed() => saving || base.OnBackButtonPressed();
}

public sealed class CustomersPage : ContentPage
{
    private readonly FinanceService finance;
    private readonly IGenericRepository api;
    private readonly AuthService auth;
    private readonly VerticalStackLayout list = new() { Spacing = 10 };
    private readonly SearchBar search = new() { Placeholder = "Search name, email, phone or address" };
    private List<JsonElement> rows = [];
    private string category = "All";
    private bool loading;

    public CustomersPage(FinanceService finance, IGenericRepository api, AuthService auth)
    {
        this.finance = finance; this.api = api; this.auth = auth;
        Shell.SetTitleView(this, new CenteredBrandHeader());
        Title = "Customers";
        var heading = new Grid { ColumnDefinitions = [new(GridLength.Star), new(GridLength.Auto)] };
        heading.Add(new Label { Text = Title, FontSize = 24, FontAttributes = FontAttributes.Bold, VerticalOptions = LayoutOptions.Center });
        var add = new Button { Text = "+ Add", HeightRequest = 42, FontSize = 13, Padding = new Thickness(14, 0), IsVisible = auth.User?.Can("Customers", "Add") == true };
        add.Clicked += async (_, _) => await OpenEditor(null);
        heading.Add(add, 1);
        var types = new ChoicePicker { Title = "Account category", ItemsSource = new[] { "All", "Individual", "Company" }, SelectedItem = "All" };
        types.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(ChoicePicker.SelectedItem)) { category = types.SelectedItem as string ?? "All"; Render(); } };
        search.TextChanged += (_, _) => Render();
        var filters = new Grid { ColumnDefinitions = [new(new GridLength(2, GridUnitType.Star)), new(GridLength.Star)], ColumnSpacing = 8 };
        search.Placeholder = "Search customers";
        filters.Add(new Border { Style = (Style)Application.Current!.Resources["Field"], Content = search });
        filters.Add(new Border { Style = (Style)Application.Current.Resources["Field"], Content = types }, 1);
        Content = new ScrollView { Content = new VerticalStackLayout { Padding = 16, Spacing = 12, Children = { heading, filters, list } } };
        this.SetDynamicResource(BackgroundColorProperty, "Canvas");
    }
    protected override async void OnAppearing() { base.OnAppearing(); await Load(); }
    private async Task Load()
    {
        if (loading) return;
        loading = true;
        try { finance.Demand("Customers"); rows = FinanceService.Read(await new CompactWorkspaceService(api).ModulesAsync("customers"), "customers", new List<JsonElement>()); Render(); }
        catch (Exception ex) { await UserFeedback.ReportAsync(ex); }
        finally { loading = false; }
    }
    private void Render()
    {
        list.Clear();
        foreach (var row in rows)
        {
            var kind = CustomerEditorPage.Read(row, "accountKind");
            if (kind.Length == 0) kind = CustomerEditorPage.Read(row, "type") == "Corporate" ? "Company" : "Individual";
            if (category != "All" && category != kind) continue;
            var text = string.Join(" ", new[] { "name", "email", "phone", "address" }.Select(key => CustomerEditorPage.Read(row, key)));
            if (!text.Contains(search.Text ?? "", StringComparison.OrdinalIgnoreCase)) continue;
            var body = new VerticalStackLayout { Spacing = 6 };
            body.Add(new Label { Text = CustomerEditorPage.Read(row, "name"), FontSize = 16, FontAttributes = FontAttributes.Bold });
            body.Add(new Label { Text = kind, FontSize = 12, TextColor = Color.FromArgb("#B99B62") });
            foreach (var key in new[] { "phone", "email" })
            {
                var contact = CustomerEditorPage.Read(row, key);
                if (contact.Length == 0) continue;
                var label = new Label { Text = contact, FontSize = 12, LineBreakMode = LineBreakMode.TailTruncation };
                label.SetDynamicResource(Label.TextColorProperty, "Muted");
                body.Add(label);
            }
            var card = new Grid { ColumnDefinitions = [new(GridLength.Star), new(GridLength.Auto)], ColumnSpacing = 10 };
            card.Add(body);
            if (auth.User?.Can("Customers", "Edit") == true)
            {
                var edit = new Button { Text = "Edit", Style = (Style)Application.Current!.Resources["Secondary"] };
                edit.Clicked += async (_, _) => await OpenEditor(row);
                edit.HeightRequest = 36;
                edit.MinimumHeightRequest = 36;
                edit.FontSize = 12;
                edit.Padding = new Thickness(14, 0);
                edit.HorizontalOptions = LayoutOptions.End;
                edit.VerticalOptions = LayoutOptions.End;
                card.Add(edit, 1);
            }
            list.Add(new Border { Padding = 14, Content = card });
        }
        if (list.Count == 0) list.Add(new Label { Text = "No matching customers" });
    }
    private Task OpenEditor(JsonElement? row) => Navigation.PushModalAsync(new CustomerEditorPage(api, finance, row, _ => Load()));
}






