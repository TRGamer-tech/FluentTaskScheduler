using System.Collections.ObjectModel;
using System.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FluentTaskScheduler.History;
using FluentTaskScheduler.Localization;
using FluentTaskScheduler.Scheduling;
using FluentTaskScheduler.Settings;
using FluentTaskScheduler.Snoozing;

namespace FluentTaskScheduler.ViewModels;

/// <summary>How the task list is ordered.</summary>
public enum TaskSort
{
    /// <summary>The order Task Scheduler lists them in: folder by folder.</summary>
    None,
    Name,
    Status,
    NextRun,
    LastRun
}

/// <summary>Which tasks the list shows, by state. The order is that of the filter's list.</summary>
public enum TaskStatusFilter
{
    All,
    Running,
    Enabled,
    Disabled,
    Snoozed
}

/// <summary>
/// The task list of one window: which tasks there are, which of them are shown and in what
/// order, what is selected, and everything that can be done to tasks from the list.
/// </summary>
/// <remarks>
/// While Task Scheduler's history log is on, the list keeps itself up to date: a run that starts
/// or ends shows on its row, and tasks that anything on the computer creates, changes or deletes
/// appear, change and disappear. While the log is off, the list is as current as its last reload,
/// except for what the app does itself: a task enabled or disabled from here is read again, one
/// started or stopped from here is asked about until it has settled and then read again, and the
/// tasks a snooze disabled or enabled are read again once the snooze is done with them. A window
/// that was away reloads the list when it comes back.
/// </remarks>
public sealed partial class TasksViewModel : ObservableObject, IDisposable
{
    private static readonly TimeSpan WatchInterval = TimeSpan.FromSeconds(2);

    /// <summary>A run that is this old can go on for hours, or for good, and is asked about less often from then on.</summary>
    private static readonly TimeSpan LongRun = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan LongRunWatchInterval = TimeSpan.FromMinutes(1);

    /// <summary>
    /// How long the list waits after a task was reported as changed before it reads the tasks
    /// again. Registering one task is reported as two changes, and a program that sets up
    /// several tasks reports many in a row; they are all answered with one reload.
    /// </summary>
    internal static readonly TimeSpan ReloadDelay = TimeSpan.FromMilliseconds(500);

    private readonly ITaskStore _store;
    private readonly ITaskRunner _runner;
    private readonly ISettingsStore _settings;
    private readonly IPrompts _prompts;
    private readonly IFilePicker _files;
    private readonly IAppLifetime _app;
    private readonly IUiThread _ui;
    private readonly TimeProvider _time;
    private readonly TaskEditorFactory _editors;
    private readonly ITaskFolders _folders;
    private readonly ITaskEventStream _stream;
    private readonly ISnoozeService _snooze;

    // Every task, by path. The rows in here are the ones shown: a reload updates them in place,
    // so selection and scroll position survive it.
    private readonly Dictionary<string, TaskRow> _all = new(StringComparer.OrdinalIgnoreCase);
    private List<string> _storeOrder = [];
    private readonly Dictionary<string, DateTimeOffset> _watched = new(StringComparer.OrdinalIgnoreCase);
    private readonly ITimer _watchTimer;
    private Task _watchCheck = Task.CompletedTask;
    private readonly ITimer _reloadTimer;
    private bool _reloadPlanned;

    /// <summary>1 from when the snooze is seen disabling or enabling tasks until a reload for that is planned. Set on any thread.</summary>
    private int _snoozeSwitchedTasks;

    private readonly ReadQueue _reads = new();

    /// <summary>How many of the reloads that show progress are not done yet.</summary>
    private int _reloads;

    private IReadOnlyList<TaskRow> _selection = [];
    private bool _disposed;

    public TasksViewModel(ITaskStore store, ITaskRunner runner, ISettingsStore settings, IPrompts prompts, IFilePicker files,
        IAppLifetime app, IUiThread ui, TimeProvider time, TaskEditorFactory editors, ITaskFolders folders, ITaskEventStream stream,
        ISnoozeService snooze)
    {
        _folders = folders;
        _store = store;
        _runner = runner;
        _settings = settings;
        _prompts = prompts;
        _files = files;
        _app = app;
        _ui = ui;
        _time = time;
        _editors = editors;
        _stream = stream;
        _snooze = snooze;
        _watchTimer = time.CreateTimer(_ => ui.Post(() => _ = CheckWatchedAsync()), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        _reloadTimer = time.CreateTimer(_ => ui.Post(ReloadAfterChange), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        _settings.Changed += OnSettingsChanged;
        _stream.RunStarted += OnRunReported;
        _stream.RunCompleted += OnRunReported;
        _stream.TaskChanged += OnTaskChanged;
        _snooze.Changed += OnSnoozeChanged;
    }

    /// <summary>The tasks to show, in the order to show them.</summary>
    public ObservableCollection<TaskRow> Tasks { get; } = [];

    /// <summary>The control that shows <see cref="Tasks"/>, for as long as there is one.</summary>
    public IListControl? ListControl { get; set; }

    [ObservableProperty] private bool _isLoading;

    /// <summary>Why the tasks could not be loaded, if they could not.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasLoadError))]
    private string? _loadError;

    public bool HasLoadError => LoadError is not null;

    [ObservableProperty] private string _searchText = "";

    /// <summary>Position of the selected <see cref="TaskStatusFilter"/> in the filter's list.</summary>
    [ObservableProperty] private int _statusFilterIndex;

    /// <summary>The folder whose tasks are shown; null for the tasks of all folders.</summary>
    [ObservableProperty] private string? _folderPath;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SortText), nameof(SortDescription))]
    private TaskSort _sort;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SortText), nameof(SortDescription))]
    private bool _sortAscending = true;

    /// <summary>The caption of the sort button: what the list is sorted by, if anything.</summary>
    public string SortText => Sort == TaskSort.None
        ? Loc.Get("Main.Toolbar.SortButton")
        : Loc.Format("Main.Toolbar.SortActiveFormat", SortAscending ? "▲" : "▼", Loc.Get("Main.Sort." + Sort));

    /// <summary>The same in words, for the tooltip and screen readers, which read the arrow of the caption as a symbol's name.</summary>
    public string SortDescription => Sort == TaskSort.None
        ? Loc.Get("Main.Toolbar.SortButton")
        : Loc.Format("Main.Toolbar.SortedByFormat", Loc.Get("Main.Sort." + Sort), Loc.Get(SortAscending ? "Main.Sort.Ascending" : "Main.Sort.Descending"));

    private bool _isOnScreen = true;

    /// <summary>
    /// False while the window is minimized or hidden in the notification area, where nobody sees the
    /// list. It is reloaded once the window is back instead: if changes were reported meanwhile, or
    /// if none would have been because the history log is off.
    /// </summary>
    public bool IsOnScreen
    {
        get => _isOnScreen;
        set
        {
            if (value == _isOnScreen) return;
            _isOnScreen = value;
            if (!value) return;

            _reloadPlanned |= !_stream.IsListening && !IsLoading;
            ReloadAfterChange();
        }
    }

    /// <summary>
    /// False for a process without administrator rights: Windows then only lists the tasks this
    /// user may read, and the list says so instead of looking complete.
    /// </summary>
    public bool ShowsEveryTask => _app.IsElevated;

    /// <summary>The task that single-task commands apply to: the only selected one.</summary>
    public TaskRow? SelectedTask => _selection.Count == 1 ? _selection[0] : null;

    public bool HasSelection => _selection.Count > 0;
    public bool HasSeveralSelected => _selection.Count > 1;
    public string SelectionText => Loc.Format("Main.Batch.SelectedCountFormat", _selection.Count);

    partial void OnSearchTextChanged(string value) => Refilter();
    partial void OnStatusFilterIndexChanged(int value) => Refilter();
    partial void OnFolderPathChanged(string? value) => Refilter();
    partial void OnSortChanged(TaskSort value) => Refilter();
    partial void OnSortAscendingChanged(bool value) => Refilter();

    /// <summary>Tells the view model what the list control has selected.</summary>
    public void Select(IReadOnlyList<TaskRow> rows)
    {
        foreach (TaskRow row in _selection.Except(rows)) row.IsSelected = false;
        foreach (TaskRow row in rows) row.IsSelected = true;
        _selection = rows;

        OnPropertyChanged(nameof(SelectedTask));
        OnPropertyChanged(nameof(HasSelection));
        OnPropertyChanged(nameof(HasSeveralSelected));
        OnPropertyChanged(nameof(SelectionText));
    }

    /// <summary>Sorts by <paramref name="by"/>; choosing the current order again reverses it.</summary>
    [RelayCommand]
    private void SortBy(TaskSort by)
    {
        if (by == Sort && by != TaskSort.None) SortAscending = !SortAscending;
        else (Sort, SortAscending) = (by, true);
    }

    /// <summary>Reads the tasks from Task Scheduler and brings the list up to date.</summary>
    /// <remarks>
    /// A reload asked for while another is under way reads again after it: the earlier one may
    /// have read the tasks before whatever the caller changed.
    /// </remarks>
    [RelayCommand]
    public async Task ReloadAsync()
    {
        _reloads++;
        IsLoading = true;
        try
        {
            await _reads.Enqueue(LoadAsync);
        }
        finally
        {
            IsLoading = --_reloads > 0;
        }
    }

    /// <summary>
    /// Completes when everything the list has been asked to read so far is read and shown.
    /// Tests wait on this instead of on the clock.
    /// </summary>
    internal Task PendingReads => _reads.Pending;

    /// <summary>Starts <paramref name="row"/>, or without one every selected task.</summary>
    [RelayCommand]
    private async Task RunAsync(TaskRow? row)
    {
        var failures = new List<string>();
        int suppressed = 0;
        foreach (TaskRow task in Targets(row))
        {
            try
            {
                if (await Task.Run(() => _runner.Run(task.Path)) == RunOutcome.Suppressed)
                {
                    suppressed++;
                    continue;
                }
                task.State = TaskRowState.Running;
                task.IsRunning = true;
                Watch(task.Path);
            }
            catch (Exception ex) when (IsTaskFailure(ex))
            {
                failures.Add(Describe(task, ex));
            }
        }

        if (suppressed > 0) await _prompts.ShowMessageAsync(Loc.Get("Tasks.Snoozed.Title"), Loc.Format("Snooze.Error.BatchBlocked", suppressed));
        await ReportAsync(failures);
    }

    [RelayCommand]
    private async Task StopAsync(TaskRow? row)
    {
        var failures = new List<string>();
        foreach (TaskRow task in Targets(row))
        {
            try
            {
                await Task.Run(() => _store.Stop(task.Path));
                task.IsRunning = false;
                Watch(task.Path); // picks up the state it settles in
            }
            catch (Exception ex) when (IsTaskFailure(ex))
            {
                failures.Add(Describe(task, ex));
            }
        }
        await ReportAsync(failures);
    }

    private async void OnEnabledChangeRequested(TaskRow row, bool enabled) => await SetEnabledAsync(row, enabled);

    /// <summary>Enables or disables one task. If Windows refuses, the row goes back to what it was.</summary>
    public async Task SetEnabledAsync(TaskRow row, bool enabled)
    {
        if (row.IsEnabled == enabled) return;
        row.IsEnabled = enabled;
        try
        {
            await Task.Run(() => _store.SetEnabled(row.Path, enabled));
            row.State = enabled ? TaskRowState.Ready : TaskRowState.Disabled;
            await _snooze.LetGoOfAsync(row.Path);
        }
        catch (Exception ex) when (IsTaskFailure(ex))
        {
            row.IsEnabled = !enabled;
            await ReportAsync([Describe(row, ex)]);
        }
        Refilter();
        ReadAgain(row.Path);
    }

    [RelayCommand]
    private Task EnableSelectedAsync() => SetSelectedEnabledAsync(true);

    [RelayCommand]
    private Task DisableSelectedAsync() => SetSelectedEnabledAsync(false);

    /// <summary>Deletes <paramref name="row"/>, or without one every selected task, after asking if the settings say to.</summary>
    [RelayCommand]
    private async Task DeleteAsync(TaskRow? row)
    {
        List<TaskRow> targets = Targets(row);
        if (targets.Count == 0) return;

        if (_settings.Current.ConfirmDelete)
        {
            string question = targets.Count == 1
                ? Loc.Format("Dialog.DeleteTask.ContentFormat", targets[0].Name)
                : Loc.Format("Dialog.BatchDelete.ContentFormat", targets.Count);
            if (!await _prompts.ConfirmAsync(Loc.Get("Dialog.ConfirmDelete.Title"), question, Loc.Get("Dialog.Common.Delete"), isDestructive: true)) return;
        }

        var failures = new List<string>();
        foreach (TaskRow task in targets)
        {
            try
            {
                await Task.Run(() => _store.Delete(task.Path));
                Remove(task);
                await _snooze.LetGoOfAsync(task.Path);
            }
            catch (TaskNotFoundException)
            {
                Remove(task); // someone else was faster; either way it is gone
            }
            catch (Exception ex) when (IsTaskFailure(ex))
            {
                failures.Add(Describe(task, ex));
            }
        }
        // A reload that was under way may put them back.
        foreach (TaskRow task in targets) ReadAgain(task.Path);
        await ReportAsync(failures);
    }

    /// <summary>Moves <paramref name="row"/>, or without one every selected task, into another folder.</summary>
    public async Task MoveToFolderAsync(TaskRow? row, string folderPath)
    {
        var failures = new List<string>();
        var moves = new List<TaskMove>();
        foreach (TaskRow task in Targets(row))
        {
            try
            {
                TaskMove move = await Task.Run(() => _folders.MoveTask(task.Path, folderPath));
                moves.Add(move);
                if (move.LostRights) failures.Add(Loc.Format("Tasks.Error.LostRights", task.Name));
                // A snooze knows its task only by the path.
                await _snooze.TaskMovedAsync(move.From, move.To);
            }
            catch (Exception ex) when (IsTaskFailure(ex))
            {
                failures.Add(Describe(task, ex));
            }
        }
        failures.AddRange(await FollowAsync(moves));
        await ReloadAsync();
        await ReportAsync(failures);
    }

    /// <summary>
    /// Brings the list up to date after <paramref name="editor"/> saved its task. The completion
    /// actions of other tasks follow a task that got a new name, and the user is told which of
    /// them could not be changed, and if the task lost its access rights with its name. Call it
    /// once the editor has closed: a window shows one dialog at a time, and the editor waits for its save.
    /// </summary>
    public async Task AfterSaveAsync(TaskEditorViewModel editor)
    {
        List<string> failures = editor is { LostRights: true, SavedPath: { } path } ? [Loc.Format("Tasks.Error.LostRights", TaskPaths.NameOf(path))] : [];
        if (editor.Renamed is { } rename) failures.AddRange(await FollowAsync([rename]));
        await ReloadAsync();
        await ReportAsync(failures);
    }

    /// <summary>
    /// Completion actions name the tasks they start by path. After tasks got new paths, this
    /// changes the tasks whose completion actions start one of them, so that they start it where
    /// it is now.
    /// </summary>
    /// <param name="moves">Each task's path before and after, in the order the moves happened.</param>
    /// <returns>What to tell the user about the tasks that could not be changed; nothing when all could.</returns>
    internal async Task<List<string>> FollowAsync(IReadOnlyList<TaskMove> moves)
    {
        if (moves.Count == 0) return [];
        // The folder tree is there on every page, also in a window whose task list has not been read yet.
        if (_all.Count == 0) await ReloadAsync();

        var failures = new List<string>();
        foreach (TaskRow row in _all.Values.Where(row => CompletionActionReferences.Follow(row.CompletionActions, moves) != row.CompletionActions).ToList())
        {
            // The task itself may have moved, along with its folder.
            string path = CompletionActionReferences.PathAfter(moves, row.Path);
            try
            {
                if (!await Task.Run(() => CompletionActionReferences.Follow(_store, path, moves)))
                    failures.Add(Loc.Format("Tasks.Error.OnlyWithPassword", row.Name));
            }
            catch (TaskNotFoundException)
            {
                // Deleted meanwhile; nothing is left that would start a task by its old path.
            }
            catch (Exception ex) when (IsTaskFailure(ex))
            {
                failures.Add(Describe(row, ex));
            }
        }
        if (failures.Count > 0) failures.Insert(0, Loc.Get("Tasks.Error.CompletionActionsKept"));
        return failures;
    }

    /// <summary>Saves the selected task as an XML file of the user's choosing.</summary>
    [RelayCommand]
    private async Task ExportAsync(TaskRow? row)
    {
        if ((row ?? SelectedTask) is not { } task) return;
        if (await _files.PickSaveFileAsync(Loc.Get("Main.Task.Export"), Loc.Get("Tasks.File.TaskXml"), "xml", task.Name) is not { } file) return;

        try
        {
            string xml = await Task.Run(() => _store.Export(task.Path));
            // Task XML declares UTF-16, so that is what the file has to be.
            await File.WriteAllTextAsync(file, xml, Encoding.Unicode);
        }
        catch (Exception ex) when (IsTaskFailure(ex) || ex is IOException or UnauthorizedAccessException)
        {
            await ReportAsync([Describe(task, ex)]);
        }
    }

    /// <summary>
    /// Lets the user pick an exported task and prepares its import; null when the user cancels or
    /// the file is not a task, which the user is told.
    /// </summary>
    public async Task<ImportTaskViewModel?> BeginImportAsync()
    {
        if (await _files.PickOpenFileAsync(Loc.Get("Dialog.ImportTask.Title"), Loc.Get("Tasks.File.TaskXml"), "xml") is not { } file) return null;

        try
        {
            string xml = await File.ReadAllTextAsync(file);
            var (info, folders) = await Task.Run(() => (_store.Inspect(xml), _folders.GetFolders()));
            return new ImportTaskViewModel(_store, _app, xml, info, Path.GetFileNameWithoutExtension(file), folders, FolderPath);
        }
        catch (Exception ex) when (ex is FormatException or IOException or UnauthorizedAccessException)
        {
            await _prompts.ShowErrorAsync(Loc.Format("Import.Error.NotATask", Path.GetFileName(file), ex.Message));
            return null;
        }
    }

    /// <summary>The row of the task at <paramref name="path"/>, if the list has it.</summary>
    public TaskRow? Find(string path) => _all.GetValueOrDefault(path);

    /// <summary>An editor for a new task in the folder being shown; it starts out as <paramref name="template"/>, or as an empty daily task.</summary>
    public TaskEditorViewModel EditNew(TaskDraft? template = null) =>
        _editors.Create(template ?? NewTask.Draft(_time.GetLocalNow().DateTime), FolderPath ?? "\\", originalPath: null, _all.Keys);

    /// <summary>Loads <paramref name="row"/> into an editor; null if it cannot be loaded, which the user is told.</summary>
    public async Task<TaskEditorViewModel?> EditAsync(TaskRow row)
    {
        try
        {
            TaskDraft draft = await Task.Run(() => _store.Load(row.Path));
            return _editors.Create(draft, row.FolderPath, row.Path, _all.Keys);
        }
        catch (TaskNotFoundException)
        {
            Remove(row);
            await _prompts.ShowErrorAsync(Loc.Format("Tasks.Error.Gone", row.Name));
            return null;
        }
        catch (Exception ex) when (IsTaskFailure(ex))
        {
            await ReportAsync([Describe(row, ex)]);
            return null;
        }
    }

    /// <summary>Restarts the app with administrator rights, so that it can list and change every task.</summary>
    [RelayCommand]
    private void RestartElevated() => _app.RestartElevated();

    public void Dispose()
    {
        _disposed = true;
        _settings.Changed -= OnSettingsChanged;
        _stream.RunStarted -= OnRunReported;
        _stream.RunCompleted -= OnRunReported;
        _stream.TaskChanged -= OnTaskChanged;
        _snooze.Changed -= OnSnoozeChanged;
        _watchTimer.Dispose();
        _reloadTimer.Dispose();
    }

    private void OnSettingsChanged(object? sender, SettingsChangedEventArgs e)
    {
        if (e.Current.ShowHiddenTasks != e.Previous.ShowHiddenTasks) _ui.Post(Refilter);
    }

    // The stream reports on a thread of its own, and what the list holds belongs to the UI
    // thread. What was posted there before the window closed can still arrive after it.
    private void OnRunReported(object? sender, TaskRun run) => _ui.Post(() => ReadAgain(run.TaskPath));

    private void OnTaskChanged(object? sender, TaskChange change) => _ui.Post(PlanReload);

    private void OnSnoozeChanged(object? sender, EventArgs e)
    {
        // Looked at here and now: the UI thread may only get to this once the tasks are switched.
        if (_snooze.State.IsBusy) Interlocked.Exchange(ref _snoozeSwitchedTasks, 1);

        _ui.Post(() =>
        {
            if (_disposed) return;
            SnoozeState state = _snooze.State;
            MarkSnoozed(state);
            if ((TaskStatusFilter)StatusFilterIndex == TaskStatusFilter.Snoozed) Refilter();

            // The rows show what the snooze did to their tasks only once those have been read again,
            // and while the history log is off, nothing else reports it.
            if (!state.IsBusy && Interlocked.Exchange(ref _snoozeSwitchedTasks, 0) == 1) PlanReload();
        });
    }

    private void MarkSnoozed(SnoozeState state)
    {
        var snoozed = new HashSet<string>(state.Tasks.Select(task => task.TaskPath), StringComparer.OrdinalIgnoreCase);
        if (state.Global is { } global) snoozed.UnionWith(global.SuspendedTasks);
        foreach (TaskRow row in _all.Values) row.IsSnoozed = snoozed.Contains(row.Path);
    }

    private void PlanReload()
    {
        if (_disposed || _reloadPlanned) return;
        _reloadPlanned = true;
        _reloadTimer.Change(ReloadDelay, Timeout.InfiniteTimeSpan);
    }

    private void ReloadAfterChange()
    {
        if (_disposed || !_reloadPlanned || !IsOnScreen) return;
        _reloadPlanned = false;
        // No progress bar for this one: nobody asked for it, and it happens while the list is in use.
        _ = _reads.Enqueue(LoadAsync);
    }

    private async Task LoadAsync()
    {
        try
        {
            IReadOnlyList<TaskRow> fresh = await Task.Run(() => _store.GetTasks());
            Merge(fresh);
            LoadError = null;
        }
        catch (Exception ex)
        {
            // Whatever Task Scheduler answered: the list keeps what it had and says that it is stale.
            Serilog.Log.Error(ex, "The tasks could not be loaded");
            LoadError = ex.Message;
        }
    }

    /// <summary>
    /// Reads one task again, because a run of it started or ended, or because it was changed from
    /// here: its state and its run times are others now. That happens after the reads asked for
    /// before, which may have found the task as it was.
    /// </summary>
    private void ReadAgain(string path)
    {
        if (!_disposed) _ = _reads.Enqueue(() => RefreshRowAsync(path));
    }

    private async Task RefreshRowAsync(string path)
    {
        if (!_all.ContainsKey(path)) return;
        try
        {
            TaskRow? fresh = await Task.Run(() => _store.GetTask(path));
            if (!_all.TryGetValue(path, out TaskRow? row)) return;

            if (fresh is null)
            {
                Remove(row);
            }
            else
            {
                row.UpdateFrom(fresh);
                Refilter();
                // A task disabled in the middle of a run is running until that is over, which somebody has to notice.
                if (row.State == TaskRowState.Running && !_stream.IsListening) Watch(path);
            }
        }
        catch (TaskAccessDeniedException)
        {
            // Listed, but not for this user to read: there is nothing new to show.
        }
        catch (Exception ex)
        {
            // Whatever went wrong, with Task Scheduler or with showing its answer: the row keeps
            // what it has until the next report or reload, and the reads after this one go on.
            Serilog.Log.Warning(ex, "Task {Path} could not be read again to bring its row up to date", path);
        }
    }

    private async Task SetSelectedEnabledAsync(bool enabled)
    {
        var changed = new List<string>();
        var failures = new List<string>();
        // One that is snoozed is disabled only until the snooze ends.
        foreach (TaskRow task in _selection.Where(task => task.IsEnabled != enabled || task.IsSnoozed).ToList())
        {
            try
            {
                await Task.Run(() => _store.SetEnabled(task.Path, enabled));
                changed.Add(task.Path);
                task.IsEnabled = enabled;
                task.State = enabled ? TaskRowState.Ready : TaskRowState.Disabled;
                await _snooze.LetGoOfAsync(task.Path);
            }
            catch (Exception ex) when (IsTaskFailure(ex))
            {
                failures.Add(Describe(task, ex));
            }
        }
        Refilter();
        foreach (string path in changed) ReadAgain(path);
        await ReportAsync(failures);
    }

    private List<TaskRow> Targets(TaskRow? row) => row is not null ? [row] : [.. _selection];

    private void Merge(IReadOnlyList<TaskRow> fresh)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (TaskRow row in fresh)
        {
            seen.Add(row.Path);
            if (_all.TryGetValue(row.Path, out TaskRow? existing) && existing.Path == row.Path)
            {
                existing.UpdateFrom(row);
            }
            else
            {
                // A task renamed in case only is found under its old path. Its row keeps that for good,
                // and so does the key in the dictionary unless it is taken out first.
                if (existing is not null) _all.Remove(existing.Path);
                _all[row.Path] = row;
                row.EnabledChangeRequested += OnEnabledChangeRequested;
            }
        }
        foreach (string gone in _all.Keys.Where(path => !seen.Contains(path)).ToList()) _all.Remove(gone);

        _storeOrder = fresh.Select(row => row.Path).ToList();
        MarkSnoozed(_snooze.State);
        Refilter();
    }

    private void Remove(TaskRow row)
    {
        _all.Remove(row.Path);
        _storeOrder.Remove(row.Path);
        _watched.Remove(row.Path);
        if (_selection.Contains(row)) Select(_selection.Where(selected => selected != row).ToList());
        Tasks.Remove(row);
    }

    /// <summary>Brings <see cref="Tasks"/> in line with the filters and the sort order, moving as few rows as possible.</summary>
    private void Refilter() => Tasks.SyncWith(Ordered(_storeOrder.Select(path => _all[path]).Where(Matches)).ToList(), ListControl);

    private bool Matches(TaskRow row)
    {
        if (row.IsHidden && !_settings.Current.ShowHiddenTasks) return false;
        if (FolderPath is { } folder && !string.Equals(row.FolderPath, folder, StringComparison.OrdinalIgnoreCase)) return false;

        bool statusFits = (TaskStatusFilter)StatusFilterIndex switch
        {
            TaskStatusFilter.Running => row.IsRunning || row.State == TaskRowState.Running,
            TaskStatusFilter.Enabled => row.IsEnabled,
            TaskStatusFilter.Disabled => !row.IsEnabled,
            TaskStatusFilter.Snoozed => row.IsSnoozed,
            _ => true
        };
        if (!statusFits) return false;

        string search = SearchText.Trim();
        return search.Length == 0
            || row.Name.Contains(search, StringComparison.CurrentCultureIgnoreCase)
            || row.Path.Contains(search, StringComparison.CurrentCultureIgnoreCase)
            || row.Category.Contains(search, StringComparison.CurrentCultureIgnoreCase)
            || row.Tags.Any(tag => tag.Contains(search, StringComparison.CurrentCultureIgnoreCase));
    }

    private IEnumerable<TaskRow> Ordered(IEnumerable<TaskRow> rows)
    {
        // A task that never ran, or will not run again, goes last whichever way the dates are sorted.
        IOrderedEnumerable<TaskRow> ByDate(Func<TaskRow, DateTime?> date) =>
            SortAscending
                ? rows.OrderBy(row => date(row) is null).ThenBy(date)
                : rows.OrderBy(row => date(row) is null).ThenByDescending(date);

        return Sort switch
        {
            TaskSort.Name => SortAscending
                ? rows.OrderBy(row => row.Name, StringComparer.CurrentCultureIgnoreCase)
                : rows.OrderByDescending(row => row.Name, StringComparer.CurrentCultureIgnoreCase),
            TaskSort.Status => SortAscending ? rows.OrderBy(row => row.State) : rows.OrderByDescending(row => row.State),
            TaskSort.NextRun => ByDate(row => row.NextRunTime),
            TaskSort.LastRun => ByDate(row => row.LastRunTime),
            _ => rows
        };
    }

    // After a start or a stop the state changes without the app doing anything more. Until it has
    // settled, the task is asked about every two seconds, or every minute once it has been running
    // for long; all watched tasks share one timer.
    private void Watch(string path)
    {
        _watched[path] = _time.GetUtcNow();
        _watchTimer.Change(WatchInterval, WatchInterval);
    }

    /// <summary>
    /// Asks Task Scheduler about the watched tasks and stops watching those that have settled.
    /// Runs on the UI thread, and one check at a time: a tick of the timer that comes before Task
    /// Scheduler has answered the last one joins that check instead of asking again.
    /// </summary>
    internal Task CheckWatchedAsync() => _watchCheck.IsCompleted ? _watchCheck = CheckWatchedOnceAsync() : _watchCheck;

    private async Task CheckWatchedOnceAsync()
    {
        List<string> paths = [.. _watched.Keys];
        if (paths.Count == 0)
        {
            // What was watched has been deleted since.
            _watchTimer.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
            return;
        }

        IReadOnlyDictionary<string, TaskRowState> states;
        try
        {
            states = await Task.Run(() => _store.GetStates(paths));
        }
        catch (Exception ex)
        {
            Serilog.Log.Warning(ex, "The state of the started tasks could not be read; trying again");
            return;
        }

        foreach (string path in paths)
        {
            if (_all.TryGetValue(path, out TaskRow? row) && states.TryGetValue(path, out TaskRowState state))
            {
                row.State = state;
                if (state == TaskRowState.Running) continue;
                row.IsRunning = false;
            }
            _watched.Remove(path);
            ReadAgain(path); // for when it ran and runs next; it may also be gone, as a task that deletes itself is
        }

        DateTimeOffset now = _time.GetUtcNow();
        TimeSpan next = _watched.Count == 0 ? Timeout.InfiniteTimeSpan
            : _watched.Values.All(since => now - since > LongRun) ? LongRunWatchInterval
            : WatchInterval;
        _watchTimer.Change(next, next);
        if ((TaskStatusFilter)StatusFilterIndex != TaskStatusFilter.All || Sort == TaskSort.Status) Refilter();
    }

    private static bool IsTaskFailure(Exception ex) =>
        ex is TaskNotFoundException or TaskAccessDeniedException or TaskAccountException
            or System.Runtime.InteropServices.COMException or InvalidOperationException or UnauthorizedAccessException;

    private string Describe(TaskRow task, Exception ex) => ex switch
    {
        TaskAccessDeniedException => Loc.Format(_app.IsElevated ? "Tasks.Error.Denied" : "Tasks.Error.DeniedNotElevated", task.Name),
        TaskNotFoundException => Loc.Format("Tasks.Error.Gone", task.Name),
        TaskExistsException taken => Loc.Format("Tasks.Error.NameTakenInFolder", task.Name, FoldersViewModel.PathText(TaskPaths.ParentOf(taken.Path))),
        TaskDuplicatedException twice => Loc.Format("Tasks.Error.Duplicated", twice.Path, twice.CopyPath),
        TaskNeedsPasswordException => Loc.Format("Tasks.Error.MoveNeedsPassword", task.Name),
        _ => Loc.Format("Tasks.Error.OtherFormat", task.Name, ex.Message)
    };

    private Task ReportAsync(List<string> failures) =>
        failures.Count == 0 ? Task.CompletedTask : _prompts.ShowErrorAsync(string.Join(Environment.NewLine, failures));
}
