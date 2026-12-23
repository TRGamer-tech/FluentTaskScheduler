using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using FluentTaskScheduler.Scheduling;
using Microsoft.Win32.TaskScheduler;
using ScheduledTask = Microsoft.Win32.TaskScheduler.Task;

namespace FluentTaskScheduler.Snoozing;

/// <summary>
/// Keeps each alarm as a hidden task of its own in a folder that the app does not list.
/// </summary>
/// <remarks>
/// An alarm must work without any file of the app, so it runs a few lines of Windows PowerShell.
/// They read the paths of the tasks to enable from the alarm itself, where they are not limited
/// by the length of a command line, and delete the alarm once all of the tasks are enabled.
/// An alarm set by the app as administrator runs as administrator too, since it has tasks to
/// enable that need it. The lines call no cmdlet, so that no module is loaded for them.
/// </remarks>
public sealed class WindowsSnoozeAlarms : ISnoozeAlarms
{
    private const string FolderName = "FluentTaskScheduler Snooze";

    /// <summary>Where the alarms are. Nothing in there is the user's, so the app shows neither the folder nor its tasks.</summary>
    internal const string FolderPath = "\\" + FolderName;

    /// <summary>
    /// How long the app has to end a snooze itself. After the computer slept, it can take a minute
    /// to notice that one has run out.
    /// </summary>
    private static readonly TimeSpan HeadStart = TimeSpan.FromMinutes(1);

    private const char Separator = '|'; // no path of a task can contain it

    private readonly string _prefix;

    public WindowsSnoozeAlarms(AppPaths paths)
    {
        // Several users, and copies of the app with data folders of their own, share the folder.
        // Each must leave the alarms of the others alone.
        using var identity = WindowsIdentity.GetCurrent();
        byte[] owner = SHA256.HashData(Encoding.UTF8.GetBytes($"{identity.User}|{Path.GetFullPath(paths.DataFolder).ToUpperInvariant()}"));
        _prefix = $"EndSnooze-{Convert.ToHexString(owner)[..12]}-";
    }

    /// <summary>Whether a task is an alarm, of whichever user.</summary>
    internal static bool Contains(string taskPath) => TaskPaths.IsWithin(taskPath, FolderPath);

    public void Set(IReadOnlyList<SnoozeAlarm> wanted)
    {
        using var service = new TaskService();
        TaskFolder? folder = service.RootFolder.SubFolders.FirstOrDefault(sub => string.Equals(sub.Name, FolderName, StringComparison.OrdinalIgnoreCase));
        if (folder is null)
        {
            if (wanted.Count == 0) return;
            folder = service.RootFolder.CreateFolder(FolderName);
        }

        var failures = new List<Exception>();
        void Try(System.Action change)
        {
            try { change(); }
            catch (Exception ex) { failures.Add(ex); }
        }

        Dictionary<string, ScheduledTask> existing = folder.Tasks
            .Where(task => task.Name.StartsWith(_prefix, StringComparison.OrdinalIgnoreCase))
            .ToDictionary(task => task.Name, StringComparer.OrdinalIgnoreCase);

        foreach (SnoozeAlarm alarm in wanted)
        {
            string name = _prefix + alarm.Key;
            string tasks = string.Join(Separator, alarm.Tasks);
            if (existing.Remove(name, out ScheduledTask? set) && set.Definition.RegistrationInfo.Documentation == tasks) continue;
            Try(() => Register(service, folder, name, alarm, tasks));
        }
        // New ones first: there is no moment at which a snoozed task has no alarm.
        foreach (string name in existing.Keys) Try(() => folder.DeleteTask(name, exceptionOnNotExists: false));

        if (wanted.Count == 0 && folder.Tasks.Count == 0) Try(() => service.RootFolder.DeleteFolder(FolderName, exceptionOnNotExists: false));
        if (failures.Count > 0) throw new AggregateException("Not every alarm for the end of a snooze could be set or removed.", failures);
    }

    private static void Register(TaskService service, TaskFolder folder, string name, SnoozeAlarm alarm, string tasks)
    {
        TaskDefinition definition = service.NewTask();
        definition.RegistrationInfo.Author = "FluentTaskScheduler";
        definition.RegistrationInfo.Description = "Ends a snooze of FluentTaskScheduler if the app does not: enables the tasks named in this task's documentation, then deletes itself.";
        definition.RegistrationInfo.Documentation = tasks;

        string user = TaskAccounts.CurrentUserName;
        if (!alarm.AtSignIn) definition.Triggers.Add(new TimeTrigger { StartBoundary = (alarm.NotBefore!.Value + HeadStart).UtcDateTime });
        // For a timed snooze as well: nothing runs for a user who is signed out when it ends.
        var signIn = new LogonTrigger { UserId = user, Delay = HeadStart };
        if (alarm.NotBefore is { } moment) signIn.StartBoundary = moment.UtcDateTime;
        definition.Triggers.Add(signIn);

        definition.Actions.Add(new ExecAction(
            Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"),
            $"-NoProfile -NonInteractive -WindowStyle Hidden -Command \"{Script(name)}\""));

        definition.Principal.RunLevel = IsElevated() ? TaskRunLevel.Highest : TaskRunLevel.LUA;
        definition.Settings.Hidden = true;
        definition.Settings.StartWhenAvailable = true;
        definition.Settings.DisallowStartIfOnBatteries = false;
        definition.Settings.StopIfGoingOnBatteries = false;
        definition.Settings.MultipleInstances = TaskInstancesPolicy.IgnoreNew;
        definition.Settings.ExecutionTimeLimit = TimeSpan.FromMinutes(10);

        TaskRegistration.Register(folder, name, definition, user, password: null, TaskLogonType.InteractiveToken, TaskCreation.CreateOrUpdate);
    }

    /// <summary>
    /// The lines an alarm runs. A task that is gone needs nothing any more; if another one cannot be
    /// enabled, the alarm stays, and the next sign-in tries again. Without a double quote, which
    /// would end the argument they are passed in.
    /// </summary>
    internal static string Script(string alarmName) => string.Join(' ',
        "$s = [Activator]::CreateInstance([Type]::GetTypeFromProgID('Schedule.Service')); $s.Connect();",
        $"$f = $s.GetFolder('{FolderPath}'); $a = $f.GetTask('{alarmName}'); $failed = 0;",
        $"foreach ($p in $a.Definition.RegistrationInfo.Documentation.Split('{Separator}')) {{",
        @"$i = $p.LastIndexOf('\');",
        "try { $s.GetFolder($p.Substring(0, [Math]::Max($i, 1))).GetTask($p.Substring($i + 1)).Enabled = $true }",
        "catch { if ($_.Exception.GetBaseException().HResult -notin -2147024894, -2147024893) { $failed++ } } }", // ERROR_FILE_NOT_FOUND, ERROR_PATH_NOT_FOUND
        "if ($failed) { exit 1 }",
        $"$f.DeleteTask('{alarmName}', 0);",
        $@"try {{ $s.GetFolder('\').DeleteFolder('{FolderName}', 0) }} catch {{ }}"); // refused while it holds other alarms

    private static bool IsElevated()
    {
        using var identity = WindowsIdentity.GetCurrent();
        return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
    }
}
