using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using FluentTaskScheduler.Snoozing;
using Microsoft.Win32.TaskScheduler;
using ScheduledTask = Microsoft.Win32.TaskScheduler.Task;

namespace FluentTaskScheduler.Scheduling;

/// <summary>The folders tasks are organised in.</summary>
public interface ITaskFolders
{
    /// <summary>The paths of all folders the user can see, the root first and every folder before its sub-folders.</summary>
    IReadOnlyList<string> GetFolders();

    /// <summary>Creates a folder, and its parents if they are missing.</summary>
    void Create(string path);

    /// <summary>Deletes a folder together with every task and folder in it.</summary>
    void Delete(string path);

    /// <summary>Moves a task into another folder.</summary>
    /// <exception cref="TaskExistsException">The folder already has a task of that name.</exception>
    /// <exception cref="TaskNeedsPasswordException">The task can only be registered with the password of its account; it is where it was.</exception>
    /// <exception cref="TaskAccessDeniedException">Windows refused a part of the move; the task is where it was.</exception>
    /// <exception cref="TaskDuplicatedException">The task could be removed neither from its folder nor from the new one.</exception>
    TaskMove MoveTask(string taskPath, string folderPath);

    /// <summary>
    /// Moves a folder with everything in it to <paramref name="newPath"/>; giving it a new name in
    /// the same place is a rename. A task that cannot be removed from the folder, or cannot be
    /// registered again without a password, stays there, and so does the folder; everything else moves.
    /// </summary>
    /// <returns>Each task that moved, in the order the moves happened.</returns>
    /// <exception cref="FolderExistsException">There is already a folder at the new path.</exception>
    /// <exception cref="InvalidOperationException">The new path lies inside the folder.</exception>
    /// <exception cref="TaskAccessDeniedException">Windows refused the move; no task moved.</exception>
    /// <exception cref="TaskNeedsPasswordException">No task moved: none can without a password, or one cannot and only the case of the name was to change.</exception>
    /// <exception cref="FolderPartlyMovedException">Some tasks moved, and at least one stayed where it was.</exception>
    IReadOnlyList<TaskMove> MoveFolder(string path, string newPath);
}

/// <summary>A task that was given a new path, by a rename or by a move to another folder.</summary>
public sealed record TaskMove(string From, string To)
{
    /// <summary>True if Windows did not let the task keep its access rights: other users who could see, change or start it may no longer be able to.</summary>
    public bool LostRights { get; init; }
}

/// <summary>The name is taken: there is already a folder where a folder was to be moved or renamed to.</summary>
public sealed class FolderExistsException : InvalidOperationException
{
    public string Path { get; }
    public FolderExistsException(string path) : base($"There is already a folder '{path}'.") => Path = path;
}

/// <summary>
/// A folder was moved only in part: the tasks in <see cref="Moved"/> went to the new folder, the
/// others stayed where they were. The inner exception says why the first of those stayed.
/// </summary>
public sealed class FolderPartlyMovedException : Exception
{
    public IReadOnlyList<TaskMove> Moved { get; }

    public FolderPartlyMovedException(IReadOnlyList<TaskMove> moved, Exception reason)
        : base("Some tasks of the folder could not be moved.", reason) => Moved = moved;
}

/// <summary>
/// Task Scheduler cannot move or rename anything. A move registers the task again in the new
/// place, under the account it already runs as, and removes the original only after that worked.
/// </summary>
public sealed class TaskFolders : ITaskFolders
{
    public IReadOnlyList<string> GetFolders()
    {
        using var service = new TaskService();
        var paths = new List<string>();
        Collect(service.RootFolder, paths);
        return paths;
    }

    public void Create(string path)
    {
        using var service = new TaskService();
        try
        {
            TaskPaths.GetOrCreateFolder(service, path);
        }
        catch (Exception ex) when (TaskSchedulerErrors.IsAccessDenied(ex))
        {
            throw new TaskAccessDeniedException(path, ex);
        }
    }

    public void Delete(string path)
    {
        if (IsRoot(path)) throw new InvalidOperationException("The root folder cannot be deleted.");

        using var service = new TaskService();
        TaskFolder folder = Find(service, path);
        try
        {
            DeleteWithContent(folder);
        }
        catch (Exception ex) when (TaskSchedulerErrors.IsAccessDenied(ex))
        {
            throw new TaskAccessDeniedException(path, ex);
        }
    }

    public TaskMove MoveTask(string taskPath, string folderPath)
    {
        using var service = new TaskService();
        var task = TaskLookup.Find(service, taskPath) ?? throw new TaskNotFoundException(taskPath);
        if (string.Equals(task.Folder.Path, folderPath, StringComparison.OrdinalIgnoreCase)) return new TaskMove(task.Path, task.Path);

        try
        {
            return Replace(task, Copy(task, TaskPaths.GetOrCreateFolder(service, folderPath)));
        }
        catch (Exception ex) when (IsRawAccessDenied(ex))
        {
            throw new TaskAccessDeniedException(taskPath, ex);
        }
    }

    public IReadOnlyList<TaskMove> MoveFolder(string path, string newPath)
    {
        if (IsRoot(path)) throw new InvalidOperationException("The root folder cannot be moved.");

        var moved = new List<TaskMove>();
        if (path == newPath) return moved;
        try
        {
            // Task Scheduler takes a name that differs only in case for the folder that has it, so
            // such a rename goes by way of a name of its own. A task that has to stay would keep
            // the folder, and with it the name, so nothing moves if there is one.
            if (string.Equals(path, newPath, StringComparison.OrdinalIgnoreCase))
            {
                string interim = $"{newPath} ({Guid.NewGuid().ToString("N")[..8]})";
                Move(path, interim, moved, onlyAsAWhole: true);
                Move(interim, newPath, moved);
            }
            else
            {
                Move(path, newPath, moved);
            }
        }
        catch (Exception ex) when (moved.Count > 0)
        {
            throw new FolderPartlyMovedException(moved, ex);
        }
        return moved;
    }

    /// <summary>The move of <see cref="MoveFolder"/>, adding each task to <paramref name="moved"/> once it has moved.</summary>
    private static void Move(string path, string newPath, List<TaskMove> moved, bool onlyAsAWhole = false)
    {
        if (TaskPaths.IsWithin(newPath, path)) throw new InvalidOperationException("A folder cannot be moved into itself.");

        using var service = new TaskService();
        TaskFolder source = Find(service, path);
        if (Exists(service, newPath)) throw new FolderExistsException(newPath);

        try
        {
            TaskFolder target = TaskPaths.GetOrCreateFolder(service, newPath);
            var copied = new List<(ScheduledTask Original, ScheduledTask Copy)>();
            var staying = new List<TaskNeedsPasswordException>();
            try
            {
                CopyContent(source, target, copied, staying);
                if (staying.Count > 0 && (onlyAsAWhole || copied.Count == 0)) throw staying[0];
            }
            catch
            {
                // Nothing was removed from the source yet. Take back the partial copy, so that the
                // failed move leaves no duplicates behind.
                try { DeleteWithContent(target); }
                catch (Exception cleanup) when (cleanup is COMException or UnauthorizedAccessException or IOException)
                {
                    Serilog.Log.Warning(cleanup, "The partial copy in {Folder} could not be removed", newPath);
                }
                throw;
            }

            // Every original goes now that its copy is in place. One that cannot be removed keeps
            // its place and loses its copy instead, and the others still move.
            Exception? failure = staying.FirstOrDefault();
            foreach (var (original, copy) in copied)
            {
                string from = original.Path;
                try
                {
                    moved.Add(Replace(original, copy));
                }
                catch (Exception ex)
                {
                    Serilog.Log.Warning(ex, "Task {Path} could not be moved and stays where it is", from);
                    failure ??= ex;
                }
            }
            RemoveIfEmpty(source);
            if (failure is not null) ExceptionDispatchInfo.Throw(failure);
        }
        catch (Exception ex) when (IsRawAccessDenied(ex))
        {
            throw new TaskAccessDeniedException(path, ex);
        }
    }

    private static void Collect(TaskFolder folder, List<string> paths)
    {
        paths.Add(folder.Path);
        TaskFolder[] subFolders;
        try
        {
            subFolders = folder.SubFolders.Where(sub => !WindowsSnoozeAlarms.HasOnlyAlarms(sub)).OrderBy(sub => sub.Name, StringComparer.CurrentCultureIgnoreCase).ToArray();
        }
        catch (Exception ex) when (ex is COMException or UnauthorizedAccessException)
        {
            Serilog.Log.Warning(ex, "The sub-folders of {Folder} could not be listed", folder.Path);
            return;
        }
        foreach (TaskFolder subFolder in subFolders) Collect(subFolder, paths);
    }

    /// <summary>
    /// Copies everything in <paramref name="source"/> to <paramref name="target"/> and notes each
    /// task copied, with its copy, and each that cannot be copied without a password.
    /// </summary>
    private static void CopyContent(TaskFolder source, TaskFolder target, List<(ScheduledTask Original, ScheduledTask Copy)> copied, List<TaskNeedsPasswordException> staying)
    {
        foreach (var task in source.Tasks.ToList())
        {
            try
            {
                copied.Add((task, Copy(task, target)));
            }
            catch (TaskNeedsPasswordException ex)
            {
                staying.Add(ex);
            }
        }
        foreach (TaskFolder sub in source.SubFolders.ToList()) CopyContent(sub, target.CreateFolder(sub.Name), copied, staying);
    }

    /// <exception cref="TaskExistsException">The target folder already has a task of that name; it is left as it is.</exception>
    /// <exception cref="TaskNeedsPasswordException">The task can only be registered with the password of its account.</exception>
    private static ScheduledTask Copy(ScheduledTask task, TaskFolder target)
    {
        TaskDefinition definition = task.Definition;
        TaskAccount account = TaskAccounts.Of(definition);
        var (userId, logonType) = TaskRegistration.Keeping(definition.Principal, account);
        if (TaskRegistration.NeedsPassword(logonType, account)) throw new TaskNeedsPasswordException(task.Path);
        return TaskRegistration.Register(target, task.Name, definition, userId, password: null, logonType, TaskCreation.Create | TaskCreation.IgnoreRegistrationTriggers);
    }

    /// <summary>Removes a task in favour of its copy (<see cref="TaskRegistration.RemoveOriginal"/>).</summary>
    private static TaskMove Replace(ScheduledTask original, ScheduledTask copy)
    {
        var move = new TaskMove(original.Path, copy.Path);
        return move with { LostRights = !TaskRegistration.RemoveOriginal(original, copy) };
    }

    private static void DeleteWithContent(TaskFolder folder)
    {
        foreach (var task in folder.Tasks.ToList()) folder.DeleteTask(task.Name);
        foreach (TaskFolder sub in folder.SubFolders.ToList()) DeleteWithContent(sub);
        folder.Parent.DeleteFolder(folder.Name);
    }

    /// <summary>Removes <paramref name="folder"/> and the folders in it that hold nothing any more; one that still holds a task stays.</summary>
    private static void RemoveIfEmpty(TaskFolder folder)
    {
        foreach (TaskFolder sub in folder.SubFolders.ToList()) RemoveIfEmpty(sub);
        if (folder.Tasks.Count == 0 && folder.SubFolders.Count == 0) folder.Parent.DeleteFolder(folder.Name);
    }

    /// <summary>Access denied as Windows raises it, not yet turned into a <see cref="TaskAccessDeniedException"/>.</summary>
    private static bool IsRawAccessDenied(Exception ex) => ex is UnauthorizedAccessException or COMException && TaskSchedulerErrors.IsAccessDenied(ex);

    private static TaskFolder Find(TaskService service, string path) =>
        Exists(service, path) ? service.GetFolder(path) : throw new DirectoryNotFoundException($"The folder '{path}' does not exist.");

    private static bool Exists(TaskService service, string path)
    {
        TaskFolder? folder = service.RootFolder;
        foreach (string name in path.Split('\\', StringSplitOptions.RemoveEmptyEntries))
        {
            folder = folder.SubFolders.FirstOrDefault(sub => string.Equals(sub.Name, name, StringComparison.OrdinalIgnoreCase));
            if (folder is null) return false;
        }
        return true;
    }

    private static bool IsRoot(string path) => path.Trim('\\').Length == 0;
}
