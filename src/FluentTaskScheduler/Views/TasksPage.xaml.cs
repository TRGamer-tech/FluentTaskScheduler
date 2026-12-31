using System.Globalization;
using FluentTaskScheduler.Controls;
using FluentTaskScheduler.Dialogs;
using FluentTaskScheduler.Localization;
using FluentTaskScheduler.Scheduling;
using FluentTaskScheduler.Shell;
using FluentTaskScheduler.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;

namespace FluentTaskScheduler.Views;

/// <summary>The list of tasks.</summary>
public sealed partial class TasksPage : Page
{
    private readonly IDialogService _dialogs;
    private readonly FoldersViewModel _folders;
    private readonly TaskDetailsFactory _details;
    private bool _dialogOpen;
    private bool _keyRepeats;
    private TaskRow? _menuRow;

    public TasksPage(TasksViewModel viewModel, SnoozeViewModel snooze, FoldersViewModel folders, TaskDetailsFactory details, IDialogService dialogs)
    {
        ViewModel = viewModel;
        Snooze = snooze;
        _folders = folders;
        _details = details;
        _dialogs = dialogs;
        InitializeComponent();
        ViewModel.ListControl = new ListViewControl(TaskList);

        // Not only once the page is on screen: Task Scheduler takes its time to list the tasks, and
        // can do so while the window is still being built.
        _ = ViewModel.ReloadAsync();
    }

    public TasksViewModel ViewModel { get; }
    public SnoozeViewModel Snooze { get; }

    /// <summary>Opens the editor for a new task and returns the path of what was created, or null.</summary>
    public Task<string?> CreateTaskAsync(TaskDraft? template = null) => ShowEditorAsync(ViewModel.EditNew(template));

    /// <summary>
    /// Selects the task at <paramref name="path"/>, scrolls to it and gives it the keyboard, so that the keys
    /// of the list are for it. Loads the list first if it does not have the task yet.
    /// </summary>
    public async Task ShowAsync(string path)
    {
        _folders.Reveal(path);
        ViewModel.SearchText = "";
        ViewModel.StatusFilterIndex = 0;
        if (ViewModel.Find(path) is null) await ViewModel.ReloadAsync();
        if (ViewModel.Find(path) is not { } row) return;

        TaskList.SelectedItem = row;

        // A list that has just been put on screen has no rows yet that could have the keyboard.
        if (TaskList.IsLoaded) Scroll();
        else TaskList.Loaded += ScrollOnce;

        void ScrollOnce(object sender, RoutedEventArgs e)
        {
            TaskList.Loaded -= ScrollOnce;
            Scroll();
        }

        void Scroll()
        {
            TaskList.ScrollIntoView(row);
            if (_dialogs.IsDialogOpen) return;

            // Only the layout makes the row that can have the keyboard.
            TaskList.UpdateLayout();
            (TaskList.ContainerFromItem(row) as Control)?.Focus(FocusState.Programmatic);
        }
    }

    /// <summary>Opens the dialog that snoozes all tasks until a moment of the user's choosing.</summary>
    public Task ShowSnoozeDialogAsync() => ShowSnoozeDialogAsync(Snooze.PickMoment());

    public static bool Not(bool value) => !value;
    public static double OpacityOf(bool isHidden) => isHidden ? 0.55 : 1;
    public static Visibility VisibleIfText(string text) => text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    public static Visibility VisibleIfSet(DateTime? time) => time is null ? Visibility.Collapsed : Visibility.Visible;
    public static Visibility VisibleIfNone(int count, bool isLoading) => count == 0 && !isLoading ? Visibility.Visible : Visibility.Collapsed;
    public static Visibility VisibleUnless(bool value) => value ? Visibility.Collapsed : Visibility.Visible;
    public static Visibility VisibleIfEither(bool first, bool second) => first || second ? Visibility.Visible : Visibility.Collapsed;

    public static string NextRunText(DateTime? time) =>
        time is { } next ? Loc.Format("Tasks.NextRunFormat", next.ToString("g", CultureInfo.CurrentCulture)) : "";

    /// <summary>For x:Bind: what a screen reader calls a control of a task's row, with the task's name, e.g. "Select Backup".</summary>
    public static string Named(string format, string taskName) => Loc.Format(format, taskName);

    private async Task<string?> ShowEditorAsync(TaskEditorViewModel editor)
    {
        // A second request (a shortcut pressed while a dialog is open) would only queue up behind it.
        if (_dialogOpen) return null;
        _dialogOpen = true;
        try
        {
            var dialog = new TaskEditorDialog(editor);
            if (await _dialogs.ShowAsync(dialog) != ContentDialogResult.Primary) return null;
        }
        finally
        {
            _dialogOpen = false;
        }
        if (editor.SavedPath is not { } path) return null;

        await ViewModel.AfterSaveAsync(editor);
        if (ViewModel.Find(path) is { } row)
        {
            TaskList.SelectedItem = row;
            TaskList.ScrollIntoView(row);
        }
        return path;
    }

    private async Task EditAsync(TaskRow row)
    {
        if (await ViewModel.EditAsync(row) is { } editor) await ShowEditorAsync(editor);
    }

    private async Task ShowSnoozeDialogAsync(SnoozeUntilViewModel moment)
    {
        if (_dialogOpen) return;
        _dialogOpen = true;
        try
        {
            await _dialogs.ShowAsync(new SnoozeDialog(moment));
        }
        finally
        {
            _dialogOpen = false;
        }
    }

    /// <summary>Shows the task's details. What the user asks for in there is carried out once the dialog has closed.</summary>
    private async Task ShowDetailsAsync(TaskRow row)
    {
        if (_dialogOpen) return;
        _dialogOpen = true;
        using TaskDetailsViewModel details = _details.Create(row);
        var dialog = new TaskDetailsDialog(details);
        try
        {
            await _dialogs.ShowAsync(dialog);
        }
        finally
        {
            _dialogOpen = false;
        }

        switch (dialog.Request)
        {
            case TaskDetailsRequest.Run: await ViewModel.RunCommand.ExecuteAsync(row); break;
            case TaskDetailsRequest.Stop: await ViewModel.StopCommand.ExecuteAsync(row); break;
            case TaskDetailsRequest.Edit: await EditAsync(row); break;
            case TaskDetailsRequest.Export: await ViewModel.ExportCommand.ExecuteAsync(row); break;
            case TaskDetailsRequest.Delete: await ViewModel.DeleteCommand.ExecuteAsync(row); break;
            case TaskDetailsRequest.SnoozeUntil: await ShowSnoozeDialogAsync(details.PickSnoozeMoment()); break;
        }
    }

    private static TaskRow RowOf(object sender) => (TaskRow)((FrameworkElement)sender).DataContext;

    private void RowMenu_Opening(object? sender, object e)
    {
        _menuRow = (RowMenu.Target as FrameworkElement)?.DataContext as TaskRow;
        FillWithFolders(RowMoveMenu.Items, () => _menuRow);
    }

    // The menu hangs on what a row shows, where the mouse finds it. The menu key asks the row itself, which is around that.
    private void TaskList_ContextRequested(UIElement sender, ContextRequestedEventArgs args)
    {
        if (args.OriginalSource is not ListViewItem { ContentTemplateRoot: FrameworkElement row }) return;
        args.Handled = true;
        RowMenu.ShowAt(row);
    }

    private void BatchMoveMenu_Opening(object? sender, object e) => FillWithFolders(BatchMoveMenu.Items, () => null);

    // The folders change while the app runs, so the menu is filled each time it opens.
    private void FillWithFolders(IList<MenuFlyoutItemBase> items, Func<TaskRow?> row)
    {
        items.Clear();
        foreach (string folder in _folders.AllPaths)
        {
            var item = new MenuFlyoutItem { Text = FoldersViewModel.PathText(folder) };
            item.Click += async (_, _) => await ViewModel.MoveToFolderAsync(row(), folder);
            items.Add(item);
        }
    }

    private async void Import_Click(object sender, RoutedEventArgs e)
    {
        if (await ViewModel.BeginImportAsync() is not { } import) return;
        if (await _dialogs.ShowAsync(new ImportTaskDialog(import)) != ContentDialogResult.Primary || import.ImportedPath is not { } path) return;

        await ViewModel.ReloadAsync();
        await ShowAsync(path);
    }

    private async void NewTask_Click(object sender, RoutedEventArgs e) => await CreateTaskAsync();

    private async void SnoozeCustom_Click(object sender, RoutedEventArgs e) => await ShowSnoozeDialogAsync();

    // The view model has to know: its next change, a refused run being enough, would open the bar again.
    private void SnoozeRestoreBar_CloseButtonClick(InfoBar sender, object args) => Snooze.DismissPendingRestores();

    private void SnoozeUnreadableBar_CloseButtonClick(InfoBar sender, object args) => Snooze.DismissUnreadableStateFile();

    private async void Shortcuts_Click(object sender, RoutedEventArgs e)
    {
        if (_dialogOpen) return;
        _dialogOpen = true;
        try
        {
            await _dialogs.ShowAsync(new ShortcutsDialog());
        }
        finally
        {
            _dialogOpen = false;
        }
    }

    private async void TaskList_ItemClick(object sender, ItemClickEventArgs e)
    {
        // A click that extends or toggles the selection is not a request to open the task.
        if (ViewModel.HasSeveralSelected || IsDown(Windows.System.VirtualKey.Control) || IsDown(Windows.System.VirtualKey.Shift)) return;
        await ShowDetailsAsync((TaskRow)e.ClickedItem);
    }

    private void TaskList_SelectionChanged(object sender, SelectionChangedEventArgs e) =>
        ViewModel.Select(TaskList.SelectedItems.Cast<TaskRow>().ToList());

    private void ClearSelection_Click(object sender, RoutedEventArgs e) => TaskList.SelectedItems.Clear();

    private void RowCheckBox_Click(object sender, RoutedEventArgs e)
    {
        var box = (CheckBox)sender;
        TaskRow row = RowOf(box);
        if (box.IsChecked == true) TaskList.SelectedItems.Add(row);
        else TaskList.SelectedItems.Remove(row);
    }

    // The row takes a press that is let go of as a click on it, and that comes before the tap. It
    // passes over a press that the badge has dealt with already.
    private void CategoryBadge_PointerPressed(object sender, PointerRoutedEventArgs e) => e.Handled = true;

    private void CategoryBadge_Tapped(object sender, TappedRoutedEventArgs e)
    {
        e.Handled = true;
        ViewModel.SearchText = RowOf(sender).Category;
    }

    private async void RunRow_Click(object sender, RoutedEventArgs e)
    {
        if (_menuRow is { } row) await ViewModel.RunCommand.ExecuteAsync(row);
    }

    private async void StopRow_Click(object sender, RoutedEventArgs e)
    {
        if (_menuRow is { } row) await ViewModel.StopCommand.ExecuteAsync(row);
    }

    private async void EditRow_Click(object sender, RoutedEventArgs e)
    {
        if (_menuRow is { } row) await EditAsync(row);
    }

    private async void ExportRow_Click(object sender, RoutedEventArgs e)
    {
        if (_menuRow is { } row) await ViewModel.ExportCommand.ExecuteAsync(row);
    }

    private async void DeleteRow_Click(object sender, RoutedEventArgs e)
    {
        if (_menuRow is { } row) await ViewModel.DeleteCommand.ExecuteAsync(row);
    }

    private async void EditAccelerator_Invoked(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        args.Handled = true;
        if (ViewModel.SelectedTask is { } row) await EditAsync(row);
    }

    // Comes before the accelerators, whose own event does not say whether the key is only still down.
    private void TaskList_PreviewKeyDown(object sender, KeyRoutedEventArgs e) => _keyRepeats = e.KeyStatus.WasKeyDown;

    private async void RunAccelerator_Invoked(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        args.Handled = true;
        // A task is started next to a run of it that is going on. With each repeat of a key that
        // is held down there would be one more.
        if (ViewModel.HasSelection && !_keyRepeats) await ViewModel.RunCommand.ExecuteAsync(null);
    }

    private async void DeleteAccelerator_Invoked(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        args.Handled = true;
        if (ViewModel.HasSelection) await ViewModel.DeleteCommand.ExecuteAsync(null);
    }

    private static bool IsDown(Windows.System.VirtualKey key) =>
        Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(key).HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);
}
