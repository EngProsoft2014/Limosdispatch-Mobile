using System.Runtime.CompilerServices;
using UIKit;

namespace LimosDispatch.Mobile.Platforms.iOS;

internal static class IosWorkspaceLayout
{
    private static readonly ConditionalWeakTable<CollectionView, object> configuredLists = new();

    internal static void Apply(Page? page)
    {
        if (page is not ContentPage content) return;

        // Let the page account for the actual navigation/tab bars, including
        // changes when tracking enters/leaves full screen. No fixed tab heights.
        content.SafeAreaEdges = new Microsoft.Maui.SafeAreaEdges(SafeAreaRegions.Container);
        Visit(content);
    }

    private static void Visit(IVisualTreeElement element)
    {
        if (element is CollectionView list)
        {
            if (!configuredLists.TryGetValue(list, out _))
            {
                configuredLists.Add(list, new object());
                list.HandlerChanged += OnListReady;
                list.Loaded += OnListReady;
            }
            ConfigureList(list);
        }
        foreach (var child in element.GetVisualChildren()) Visit(child);
    }

    private static void OnListReady(object? sender, EventArgs args)
    {
        if (sender is CollectionView list) ConfigureList(list);
    }

    private static void ConfigureList(CollectionView list)
    {
        // The page already reserves the bar safe areas. UIKit's automatic inset
        // otherwise adds a second top gap when a refreshed tab is revisited.
        if (list.Handler?.PlatformView is UIView view && FindScroll(view) is { } scroll)
            scroll.ContentInsetAdjustmentBehavior = UIScrollViewContentInsetAdjustmentBehavior.Never;
    }

    private static UIScrollView? FindScroll(UIView view)
    {
        if (view is UIScrollView scroll) return scroll;
        foreach (var child in view.Subviews)
            if (FindScroll(child) is { } found) return found;
        return null;
    }
}
