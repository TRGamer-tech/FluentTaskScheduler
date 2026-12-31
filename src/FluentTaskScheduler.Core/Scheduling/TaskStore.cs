using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using FluentTaskScheduler.Snoozing;
using Microsoft.Win32.TaskScheduler;
using ScheduledTask = Microsoft.Win32.TaskScheduler.Task;

namespace FluentTaskScheduler.Scheduling;

/// <inheritdoc cref="ITaskStore"/>
public sealed class TaskStore : ITaskStore
{
    // Every operation opens its own short-lived session with the Task Scheduler service.
    private static TaskService Open() => new();

    /// <summary>
    /// How many folders are read at the same time. Task Scheduler answers several readers at once, and
    /// nearly all of the time goes into waiting for its answers. The other processors are for the window.
    /// </summary>
    private static readonly int SideBySide = Math.Clamp(Environment.ProcessorCount / 2, 1, 4);

    public IReadOnlyList<TaskRow> GetTasks(bool ofWindowsToo = true)
    {
        var folders = new List<string>();
        using (var service = Open()) AddFolders(service.RootFolder, folders, ofWindowsToo);

        var rows = new List<TaskRow>[folders.Count];
        try
        {
            // Every reader has a session of its own. The tasks end up in the order of the folders all the same.
            Parallel.For(0, folders.Count, new ParallelOptions { MaxDegreeOfParallelism = SideBySide }, Open,
                (i, _, service) =>
                {
                    rows[i] = TasksIn(service, folders[i]);
                    return service;
                },
                service => service.Dispose());
        }
        catch (AggregateException ex)
        {
            // Every reader reports its own trouble. The first says what is wrong.
            ExceptionDispatchInfo.Throw(ex.InnerExceptions[0]);
        }
        return [.. rows.SelectMany(inFolder => inFolder)];
    }

    /// <summary>
    /// Adds the path of <paramref name="folder"/> and of every folder below it. The tree is walked by
    /// hand instead of using <c>TaskFolder.AllTasks</c>: that enumeration stops at the first folder or
    /// task it cannot read, and everything after it would be missing.
    /// </summary>
    internal static void AddFolders(TaskFolder folder, List<string> paths, bool ofWindowsToo = true)
    {
        if (!ofWindowsToo && WindowsTasks.IsTheirFolder(folder.Path)) return;
        paths.Add(folder.Path);

        TaskFolder[] subFolders;
        try
        {
            subFolders = folder.SubFolders.ToArray();
        }
        catch (Exception ex) when (ex is COMException or UnauthorizedAccessException or IOException)
        {
            Serilog.Log.Warning(ex, "The sub-folders of {Folder} could not be listed", folder.Path);
            return;
        }

        foreach (var subFolder in subFolders) AddFolders(subFolder, paths, ofWindowsToo);
    }

    /// <summary>
    /// The tasks right in a folder. One that cannot be read, or was deleted since the tree was walked,
    /// has none: Task Scheduler reports the latter as a file or path that does not exist.
    /// </summary>
    internal static List<TaskRow> TasksIn(TaskService service, string folder)
    {
        var rows = new List<TaskRow>();
        try
        {
            if (service.GetFolder(folder) is { } found)
                foreach (var task in found.Tasks.Where(task => !WindowsSnoozeAlarms.Contains(task.Path))) rows.Add(TaskRowReader.Read(task));
        }
        catch (Exception ex) when (ex is COMException or UnauthorizedAccessException or IOException)
        {
            Serilog.Log.Warning(ex, "The tasks in folder {Folder} could not be listed", folder);
        }
        return rows;
    }

    public TaskRow? GetTask(string path)
    {
        using var service = Open();
        return TaskLookup.Find(service, path) is { } task ? TaskRowReader.Read(task) : null;
    }

    public bool Exists(string path)
    {
        using var service = Open();
        try
        {
            return TaskLookup.Find(service, path) is not null;
        }
        catch (TaskAccessDeniedException)
        {
            return true;
        }
    }

    public IReadOnlyDictionary<string, TaskRowState> GetStates(IEnumerable<string> paths)
    {
        using var service = Open();
        var states = new Dictionary<string, TaskRowState>(StringComparer.OrdinalIgnoreCase);
        foreach (string path in paths)
        {
            if (service.GetTask(path) is { } task) states[path] = TaskRowReader.ToRowState(task.State);
        }
        return states;
    }

    public int CountRunningTasks()
    {
        using var service = Open();
        return service.GetRunningTasks(includeHidden: true).Select(instance => instance.Path).Where(path => !WindowsSnoozeAlarms.Contains(path)).Distinct(StringComparer.OrdinalIgnoreCase).Count();
    }

    public TaskDraft Load(string path)
    {
        using var service = Open();
        var task = Find(service, path);
        try
        {
            return TaskDraftReader.Read(task);
        }
        catch (Exception ex) when (TaskSchedulerErrors.IsAccessDenied(ex))
        {
            // Every task is listed, but not every one may be read.
            throw new TaskAccessDeniedException(path, ex);
        }
    }

    public CompletionActions GetCompletionActions(string path)
    {
        using var service = Open();
        if (service.GetTask(path) is not { } task) return CompletionActions.None;

        // Only the description is wanted, so the task's XML is read as text. Loading the
        // definition would fail for tasks this user may not read or this library cannot interpret.
        try
        {
            var description = System.Xml.Linq.XElement.Parse(task.Xml)
                .Elements().FirstOrDefault(element => element.Name.LocalName == "RegistrationInfo")
                ?.Elements().FirstOrDefault(element => element.Name.LocalName == "Description");
            return TaskMetadata.Split(description?.Value).CompletionActions;
        }
        catch (Exception ex) when (ex is COMException or UnauthorizedAccessException or IOException or System.Xml.XmlException)
        {
            // Not logged: this is asked for every run that ends on the computer, and a task whose
            // description cannot be read, or that was deleted just now, is simply one without
            // completion actions.
            return CompletionActions.None;
        }
    }

    public string Save(TaskDraft draft, string folderPath, string? originalPath = null, string? password = null, TaskDraft? loaded = null)
    {
        using var service = Open();

        ScheduledTask? original = originalPath is null ? null : Find(service, originalPath);
        TaskDraft? baseline = original is null ? null : TaskDraftReader.Read(original);
        if (baseline is not null && loaded is not null) draft = draft.Onto(now: baseline, loaded);
        TaskDefinition definition = original?.Definition ?? service.NewTask();
        TaskDraftWriter.Apply(draft, baseline, definition);

        // The account is only rewritten when it was chosen in the editor. An untouched task keeps
        // its principal exactly, including logon types the editor has no notion of.
        string? userId;
        TaskLogonType logonType;
        if (baseline is null || draft.Account != baseline.Account)
        {
            (userId, logonType) = TaskAccounts.ToRegistration(draft.Account);
            password = null;
        }
        else
        {
            (userId, logonType) = TaskRegistration.Keeping(definition.Principal, baseline.Account);
        }

        TaskFolder folder = original?.Folder ?? TaskPaths.GetOrCreateFolder(service, folderPath);
        ScheduledTask Register(string name, TaskCreation creation) =>
            TaskRegistration.Register(folder, name, definition, userId, password, logonType, creation);

        // Only a task saved under its own name replaces what is registered there. A new task, or
        // one given a new name, must not take the place of a task that already has that name.
        if (original is null) return Register(draft.Name, TaskCreation.Create).Path;
        if (original.Name == draft.Name) return Register(draft.Name, TaskCreation.CreateOrUpdate).Path;

        // Task Scheduler takes a name that differs only in case for the task that has it, so such
        // a rename goes by way of a name of its own.
        bool hasItsRights = true;
        if (string.Equals(original.Name, draft.Name, StringComparison.OrdinalIgnoreCase))
        {
            ScheduledTask interim = Register($"{draft.Name} ({Guid.NewGuid().ToString("N")[..8]})", TaskCreation.Create | TaskCreation.IgnoreRegistrationTriggers);
            hasItsRights = TaskRegistration.RemoveOriginal(original, interim);
            original = interim;
        }

        ScheduledTask renamed = Register(draft.Name, TaskCreation.Create);
        hasItsRights &= TaskRegistration.RemoveOriginal(original, renamed);
        return hasItsRights ? renamed.Path : throw new TaskLostRightsException(renamed.Path);
    }

    public void SetCompletionActions(string path, CompletionActions actions)
    {
        using var service = Open();
        var task = Find(service, path);
        TaskDefinition definition = task.Definition;
        var metadata = TaskMetadata.Split(definition.RegistrationInfo.Description);
        definition.RegistrationInfo.Description = TaskMetadata.Combine(metadata.Description, metadata.Category, metadata.Tags, actions);

        var (userId, logonType) = TaskRegistration.Keeping(definition.Principal, TaskAccounts.Of(definition));
        TaskRegistration.Register(task.Folder, task.Name, definition, userId, password: null, logonType, TaskCreation.CreateOrUpdate | TaskCreation.IgnoreRegistrationTriggers);
    }

    public void SetEnabled(string path, bool enabled)
    {
        using var service = Open();
        var task = Find(service, path);
        try
        {
            task.Enabled = enabled;
        }
        catch (Exception ex) when (TaskSchedulerErrors.IsAccessDenied(ex))
        {
            throw new TaskAccessDeniedException(path, ex);
        }
    }

    public void Run(string path, bool force = true)
    {
        using var service = Open();
        var task = Find(service, path);
        try
        {
            // Ignoring constraints does more than the name says: besides the conditions it skips
            // the task's rule for multiple instances, so a second instance starts next to one
            // that is already running. A plain run leaves both to Task Scheduler.
            if (force) task.RunEx(TaskRunFlags.IgnoreConstraints, 0, null);
            else task.Run();
        }
        catch (Exception ex) when (TaskSchedulerErrors.IsAccessDenied(ex))
        {
            throw new TaskAccessDeniedException(path, ex);
        }
    }

    public void Stop(string path)
    {
        using var service = Open();
        var task = Find(service, path);
        try
        {
            task.Stop();
        }
        catch (Exception ex) when (TaskSchedulerErrors.IsAccessDenied(ex))
        {
            throw new TaskAccessDeniedException(path, ex);
        }
    }

    public void Delete(string path)
    {
        using var service = Open();
        var task = Find(service, path);
        try
        {
            task.Folder.DeleteTask(task.Name);
        }
        catch (Exception ex) when (TaskSchedulerErrors.IsAccessDenied(ex))
        {
            throw new TaskAccessDeniedException(path, ex);
        }
    }

    public string Export(string path)
    {
        using var service = Open();
        var task = Find(service, path);
        try
        {
            return task.Xml;
        }
        catch (Exception ex) when (TaskSchedulerErrors.IsAccessDenied(ex))
        {
            throw new TaskAccessDeniedException(path, ex);
        }
    }

    public TaskImportInfo Inspect(string xml)
    {
        using var service = Open();
        var definition = Parse(service, xml);
        var principal = definition.Principal;
        string id = principal.LogonType == TaskLogonType.Group ? principal.GroupId ?? "" : principal.UserId ?? "";

        // Read the way the editor reads a task, so the two agree on the account and on whether its
        // password is needed. (The library's RequiresPassword compares names, and does not know the
        // current user by the SID an exported task has.)
        TaskDraft task = TaskDraftReader.Read(definition);
        return new TaskImportInfo(
            task.Account,
            AccountExistsHere: id.Length == 0 || TaskAccounts.Exists(id),
            task.HighestPrivileges,
            task.StoresPassword)
        {
            Triggers = task.Triggers,
            Actions = task.Actions
        };
    }

    public string Import(string xml, TaskImportOptions options)
    {
        using var service = Open();
        var definition = Parse(service, xml);
        var principal = definition.Principal;

        if (options.HighestPrivileges is bool highest)
            principal.RunLevel = highest ? TaskRunLevel.Highest : TaskRunLevel.LUA;

        string? userId, password = null;
        TaskLogonType logonType;
        if (options.Account is { } account)
        {
            string? previousUser = principal.UserId;
            (userId, logonType) = TaskAccounts.ToRegistration(account);
            Retarget(definition, previousUser, TaskAccounts.TriggerUser(account));
        }
        else
        {
            account = TaskAccounts.Of(definition);
            (userId, logonType) = TaskRegistration.Keeping(principal, account);
            if (TaskRegistration.NeedsPassword(logonType, account)) password = options.Password;
        }

        var folder = TaskPaths.GetOrCreateFolder(service, options.FolderPath);
        return TaskRegistration.Register(folder, options.Name, definition, userId, password, logonType, TaskCreation.Create).Path;
    }

    /// <summary>
    /// Logon and session triggers can name the user they watch. In a task brought over from
    /// another account that is usually the account the task ran as, or one unknown here; both
    /// would stop the task from being registered or from ever firing.
    /// </summary>
    private static void Retarget(TaskDefinition definition, string? previousUser, string? newUser)
    {
        bool ShouldReplace(string? triggerUser) =>
            !string.IsNullOrEmpty(triggerUser)
            && (string.Equals(triggerUser, previousUser, StringComparison.OrdinalIgnoreCase) || !TaskAccounts.Exists(triggerUser));

        foreach (var trigger in definition.Triggers)
        {
            switch (trigger)
            {
                case LogonTrigger logon when ShouldReplace(logon.UserId): logon.UserId = newUser; break;
                case SessionStateChangeTrigger session when ShouldReplace(session.UserId): session.UserId = newUser; break;
            }
        }
    }

    private static TaskDefinition Parse(TaskService service, string xml)
    {
        var definition = service.NewTask();
        try
        {
            definition.XmlText = WithoutDeclaration(xml);
        }
        catch (Exception ex) when (ex is System.Xml.XmlException or InvalidOperationException or ArgumentException or COMException)
        {
            // The parser's words only: whoever shows this already says that the file is not a task.
            throw new FormatException(ex.Message, ex);
        }
        return definition;
    }

    /// <summary>
    /// The declaration names the encoding of the file that <paramref name="xml"/> was read from.
    /// Task Scheduler is handed a string, which is UTF-16, and refuses one that says it is UTF-8.
    /// </summary>
    internal static string WithoutDeclaration(string xml) => Regex.Replace(xml, @"\A<\?xml\s.*?\?>", "", RegexOptions.Singleline);

    private static ScheduledTask Find(TaskService service, string path) =>
        TaskLookup.Find(service, path) ?? throw new TaskNotFoundException(path);
}
