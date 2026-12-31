using FluentTaskScheduler.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;

namespace FluentTaskScheduler.Controls;

/// <summary>A list view, the way the view model of its rows sees it.</summary>
internal sealed class ListViewControl(ListView list) : IListControl
{
    public IList<object> SelectedItems => list.SelectedItems;

    public object? FocusedItem
    {
        get
        {
            // The keyboard can be on a button in the row. No window, no keyboard: the list is told what to show before it is put into one.
            DependencyObject? element = list.XamlRoot is { } root ? FocusManager.GetFocusedElement(root) as UIElement : null;
            while (element is not null and not ListViewItem) element = VisualTreeHelper.GetParent(element);
            // Null for a row of another list.
            return element is null ? null : list.ItemFromContainer(element);
        }
    }

    public object? FirstVisibleItem =>
        list.ItemsPanelRoot is ItemsStackPanel { FirstVisibleIndex: >= 0 and var first } && first < list.Items.Count ? list.Items[first] : null;

    public void ScrollToTop(object row) => list.ScrollIntoView(row, ScrollIntoViewAlignment.Leading);
}
