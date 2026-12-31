using Microsoft.Win32.TaskScheduler;
using ScheduledTask = Microsoft.Win32.TaskScheduler.Task;

namespace FluentTaskScheduler.Scheduling;

/// <summary>Finds a task by its path, and tells one that is not there from one this user may not read.</summary>
internal static class TaskLookup
{
    // HRESULTs Task Scheduler answers with when there is no task at a path.
    private const int FileNotFound = unchecked((int)0x80070002); // ERROR_FILE_NOT_FOUND: the folder has no such task
    private const int PathNotFound = unchecked((int)0x80070003); // ERROR_PATH_NOT_FOUND: there is no such folder
    private const int InvalidName = unchecked((int)0x8007007B);  // ERROR_INVALID_NAME: no task can be called that

    /// <returns>Null if there is no such task.</returns>
    /// <exception cref="TaskAccessDeniedException">There is one, but Windows does not let this user read it.</exception>
    public static ScheduledTask? Find(TaskService service, string path)
    {
        if (service.GetTask(path) is { } task) return task;

        // The library answers null whatever the reason, so Task Scheduler is asked for it directly.
        try
        {
            dynamic scheduler = Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service", throwOnError: true)!)!;
            scheduler.Connect();
            scheduler.GetFolder(TaskPaths.Root).GetTask(path);
        }
        catch (Exception ex) when (ex.HResult is FileNotFound or PathNotFound or InvalidName)
        {
            return null;
        }
        catch (Exception ex) when (TaskSchedulerErrors.IsAccessDenied(ex))
        {
            throw new TaskAccessDeniedException(path, ex);
        }

        // It has been created since the library looked.
        return service.GetTask(path);
    }
}
