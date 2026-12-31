namespace FluentTaskScheduler.ViewModels;

/// <summary>The control that shows a list, as far as somebody who changes the list has to know about it.</summary>
public interface IListControl
{
    /// <summary>The rows that are selected. One that is added gets selected, and one that is removed is no longer.</summary>
    IList<object> SelectedItems { get; }

    /// <summary>The row that has the keyboard, or something in it that has. Null when the keyboard is elsewhere.</summary>
    object? FocusedItem { get; }

    /// <summary>The first row on screen, if only a part of it.</summary>
    object? FirstVisibleItem { get; }

    /// <summary>Scrolls until <paramref name="row"/> is the first one on screen.</summary>
    void ScrollToTop(object row);
}
