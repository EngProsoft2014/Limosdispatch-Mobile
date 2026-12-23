#if ANDROID
using Android.Runtime;
#endif
using System.Net.Http.Json;
using System.Text.Json;
using LimosDispatch.Core.Helpers;

namespace LimosDispatch.Mobile.Services;

public sealed record StoreRelease(string Version, Uri StoreUrl);

public sealed class StoreUpdateService
{
    private readonly SemaphoreSlim gate = new(1, 1);
    private static readonly HttpClient storeClient = new() { Timeout = TimeSpan.FromSeconds(12) };
    private bool checkedThisVisit;
    public void BeginVisit() => checkedThisVisit = false;

    public async Task CheckAsync()
    {
        if (checkedThisVisit || !await gate.WaitAsync(0)) return;
        try
        {
            if (Connectivity.Current.NetworkAccess != NetworkAccess.Internet) return;
            // Wait for startup routing; never block login or present over another permission/dialog.
            await Task.Delay(600);
            var root = Application.Current?.Windows.FirstOrDefault()?.Page;
            if (root is null || root is Pages.StartupPage || root.Navigation.ModalStack.Count != 0) return;
            checkedThisVisit = true;
            var release = await LatestAsync();
            if (release is null) return;
            await MainThread.InvokeOnMainThreadAsync(async () =>
            {
                if (Application.Current?.Windows.FirstOrDefault()?.Page != root || root.Navigation.ModalStack.Count != 0) return;
                await root.Navigation.PushModalAsync(new Pages.StoreUpdatePage(release), false);
            });
        }
        catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"Store update check unavailable: {ex.GetType().Name}"); }
        finally { gate.Release(); }
    }

    private static async Task<StoreRelease?> LatestAsync()
    {
#if ANDROID
        using var manager = Xamarin.Google.Android.Play.Core.AppUpdate.AppUpdateManagerFactory.Create(global::Android.App.Application.Context);
        var pending = new TaskCompletionSource<Java.Lang.Object?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var task = manager.GetAppUpdateInfo();
        using var listener = new PlayResult(pending);
        task.AddOnCompleteListener(listener);
        var result = await pending.Task.WaitAsync(TimeSpan.FromSeconds(12));
        using var info = result?.JavaCast<Xamarin.Google.Android.Play.Core.AppUpdate.AppUpdateInfo>();
        if (info is null || info.UpdateAvailability() != 2 || !long.TryParse(AppInfo.Current.BuildString, out var build) || info.AvailableVersionCode() <= build) return null;
        return new("", new Uri("https://play.google.com/store/apps/details?id=" + Uri.EscapeDataString(AppInfo.Current.PackageName)));
#elif IOS
        var country = System.Globalization.RegionInfo.CurrentRegion.TwoLetterISORegionName;
        var url = "https://itunes.apple.com/lookup?bundleId=" + Uri.EscapeDataString(AppInfo.Current.PackageName) + "&country=" + Uri.EscapeDataString(country);
        using var json = await storeClient.GetFromJsonAsync<JsonDocument>(url);
        if (json is null || !json.RootElement.TryGetProperty("results", out var results)) return null;
        foreach (var row in results.EnumerateArray())
        {
            if (row.GetProperty("bundleId").GetString() != AppInfo.Current.PackageName) continue;
            var version = row.GetProperty("version").GetString();
            if (!StoreVersion.IsNewer(version, AppInfo.Current.VersionString)) return null;
            if (!Uri.TryCreate(row.GetProperty("trackViewUrl").GetString(), UriKind.Absolute, out var link) || link.Scheme != "https" || link.Host != "apps.apple.com") return null;
            return new(version!, link);
        }
        return null;
#else
        return null;
#endif
    }
#if ANDROID
    private sealed class PlayResult(TaskCompletionSource<Java.Lang.Object?> source) : Java.Lang.Object, global::Android.Gms.Tasks.IOnCompleteListener
    {
        public void OnComplete(global::Android.Gms.Tasks.Task task)
        {
            if (task.IsSuccessful) source.TrySetResult(task.Result);
            else source.TrySetResult(null);
        }
    }
#endif
}



