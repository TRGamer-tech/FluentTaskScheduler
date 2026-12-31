using System.Runtime.InteropServices;
using Microsoft.Win32.TaskScheduler;
using ScheduledTask = Microsoft.Win32.TaskScheduler.Task;

namespace FluentTaskScheduler.Scheduling;

/// <summary>Registering a task definition in a folder, shared by everything that writes tasks.</summary>
internal static class TaskRegistration
{
    // HRESULTs Task Scheduler answers with when the account of a task cannot be used.
    private const int LogonFailure = unchecked((int)0x8007052E);        // ERROR_LOGON_FAILURE: wrong or missing password
    private const int NoneMapped = unchecked((int)0x80070534);          // ERROR_NONE_MAPPED: the account does not exist
    private const int AccountRestriction = unchecked((int)0x8007052F);  // ERROR_ACCOUNT_RESTRICTION: e.g. blank password
    private const int AlreadyExists = unchecked((int)0x800700B7);       // ERROR_ALREADY_EXISTS: TaskCreation.Create found a task of that name

    /// <summary>
    /// The user ID and logon type that register a definition under the principal it already has,
    /// including logon types the editor has no notion of.
    /// </summary>
    /// <param name="account">What <see cref="TaskAccounts.Of"/> says for the definition. It may have had to ask a domain, so it is not asked twice.</param>
    public static (string? UserId, TaskLogonType LogonType) Keeping(TaskPrincipal principal, TaskAccount account) => principal.LogonType switch
    {
        TaskLogonType.ServiceAccount => (TaskAccounts.ToRegistration(account).UserId, TaskLogonType.ServiceAccount),
        var logonType => (TaskAccounts.NameOf(account, principal), logonType)
    };

    /// <summary>
    /// Whether Windows wants the password of the account whenever the task is registered. It does if
    /// it keeps that password for the task. For a task that runs whether or not its user is logged on
    /// without storing one (S4U), it does if the user is somebody else, and no administrator is exempt.
    /// </summary>
    public static bool NeedsPassword(TaskLogonType logonType, TaskAccount account) => logonType switch
    {
        TaskLogonType.Password or TaskLogonType.InteractiveTokenOrPassword => true,
        TaskLogonType.S4U => account != TaskAccount.CurrentUser,
        _ => false
    };

    /// <param name="creation">
    /// <see cref="TaskCreation.Create"/> for a task that must not take the place of another one,
    /// <see cref="TaskCreation.CreateOrUpdate"/> only for saving a task under its own name. With
    /// <see cref="TaskCreation.IgnoreRegistrationTriggers"/>, a task that starts whenever it is
    /// registered does not: for a task that nobody has edited.
    /// </param>
    /// <returns>The task as Task Scheduler registered it.</returns>
    /// <exception cref="TaskExistsException">The folder already has a task of that name, and <paramref name="creation"/> does not allow replacing it.</exception>
    /// <exception cref="TaskAccessDeniedException">Windows refused the registration.</exception>
    /// <exception cref="TaskAccountException">The account or its password was not accepted.</exception>
    public static ScheduledTask Register(TaskFolder folder, string name, TaskDefinition definition, string? userId, string? password, TaskLogonType logonType, TaskCreation creation)
    {
        try
        {
            return folder.RegisterTaskDefinition(name, definition, creation, userId, password, logonType);
        }
        catch (Exception ex) when (TaskSchedulerErrors.IsAccessDenied(ex))
        {
            throw new TaskAccessDeniedException(TaskPaths.Combine(folder.Path, name), ex);
        }
        catch (COMException ex) when (ex.HResult is LogonFailure or NoneMapped or AccountRestriction)
        {
            throw new TaskAccountException(ex.Message, ex);
        }
        catch (COMException ex) when (ex.HResult == AlreadyExists)
        {
            throw new TaskExistsException(TaskPaths.Combine(folder.Path, name), ex);
        }
    }

    /// <summary>
    /// The second half of a rename or a move: Task Scheduler can do neither, so the task has been
    /// registered again as <paramref name="copy"/>, and the original goes now. If it cannot be
    /// removed, the copy is taken back instead, so that the task stays where it was rather than
    /// running twice. An original that is gone already is fine.
    /// </summary>
    /// <returns>False if the original had access rights that Windows did not let the copy have. It is complete otherwise.</returns>
    /// <exception cref="TaskAccessDeniedException">Windows refused to remove the original.</exception>
    /// <exception cref="TaskDuplicatedException">Neither the original nor the copy could be removed.</exception>
    public static bool RemoveOriginal(ScheduledTask original, ScheduledTask copy)
    {
        string path = original.Path, copyPath = copy.Path;
        string? rights = null;
        try
        {
            rights = TaskAccessList.Needed(TaskAccessList.Of(original), TaskAccessList.Of(copy));
        }
        catch (Exception ex)
        {
            Serilog.Log.Warning(ex, "The access rights of task {Path} could not be compared with those of its copy {Copy}", path, copyPath);
        }

        try
        {
            Delete(original);
        }
        catch (Exception ex)
        {
            try
            {
                Delete(copy);
            }
            catch (Exception rollback)
            {
                Serilog.Log.Error(rollback, "Task {Path} could not be removed, and neither could its copy {Copy}", path, copyPath);
                throw new TaskDuplicatedException(path, copyPath, ex);
            }
            if (TaskSchedulerErrors.IsAccessDenied(ex)) throw new TaskAccessDeniedException(path, ex);
            throw;
        }

        // Only now: rights that forbid to delete the task would have kept the copy from being taken back.
        if (rights is null) return true;
        try
        {
            TaskAccessList.Give(copy, rights);
            return true;
        }
        catch (Exception ex)
        {
            Serilog.Log.Warning(ex, "Task {Path} could not be given the access rights it had as {Original}: {Rights}", copyPath, path, rights);
            return false;
        }
    }

    private static void Delete(ScheduledTask task)
    {
        try
        {
            task.Folder.DeleteTask(task.Name, exceptionOnNotExists: false);
        }
        catch (DirectoryNotFoundException)
        {
            // Its folder is gone, and the task with it.
        }
    }
}

/// <summary>Paths of tasks and folders in Task Scheduler: backslash-separated, "\" for the root.</summary>
public static class TaskPaths
{
    public const string Root = "\\";

    public static string Combine(string folderPath, string name) => folderPath.TrimEnd('\\') + "\\" + name;

    /// <summary>The folder a task or folder is in; the root for anything directly below it.</summary>
    public static string ParentOf(string path)
    {
        int separator = path.TrimEnd('\\').LastIndexOf('\\');
        return separator <= 0 ? Root : path[..separator];
    }

    public static string NameOf(string path) => path.TrimEnd('\\') is var trimmed ? trimmed[(trimmed.LastIndexOf('\\') + 1)..] : path;

    /// <summary>True when <paramref name="path"/> is <paramref name="folderPath"/> or lies somewhere below it.</summary>
    public static bool IsWithin(string path, string folderPath) =>
        string.Equals(path, folderPath, StringComparison.OrdinalIgnoreCase)
        || path.StartsWith(folderPath.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase);

    /// <summary>The folder at <paramref name="path"/>, created along with any missing parents.</summary>
    internal static TaskFolder GetOrCreateFolder(TaskService service, string path)
    {
        TaskFolder folder = service.RootFolder;
        foreach (string name in path.Split('\\', StringSplitOptions.RemoveEmptyEntries))
        {
            folder = folder.SubFolders.FirstOrDefault(sub => string.Equals(sub.Name, name, StringComparison.OrdinalIgnoreCase))
                     ?? folder.CreateFolder(name);
        }
        return folder;
    }
}
