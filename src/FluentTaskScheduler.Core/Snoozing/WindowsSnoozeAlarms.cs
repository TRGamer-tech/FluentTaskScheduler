using System.Globalization;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Text.RegularExpressions;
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
/// by the length of a command line, and delete the alarm once all of the tasks are enabled. If
/// some cannot be, the alarm stays for these alone and tries again at each sign-in.
/// An alarm set by the app as administrator runs as administrator too, since it has tasks to
/// enable that need it. The lines call no cmdlet, so that no module is loaded for them.
/// </remarks>
public sealed partial class WindowsSnoozeAlarms : ISnoozeAlarms
{
    private const string FolderName = "FluentTaskScheduler Snooze";

    /// <summary>Where the alarms are.</summary>
    internal const string FolderPath = "\\" + FolderName;

    private const string NameStart = "EndSnooze-";

    /// <summary>
    /// How long the app has to end a snooze itself. After the computer slept, it can take a minute
    /// to notice that one has run out.
    /// </summary>
    private static readonly TimeSpan HeadStart = TimeSpan.FromMinutes(1);

    /// <summary>
    /// How late an alarm may go off if the computer slept at its moment. Windows makes up for a
    /// missed start only if the trigger has an end, some ten minutes after it is back.
    /// </summary>
    private static readonly TimeSpan LongestDelay = TimeSpan.FromDays(365);

    private const char Separator = '|'; // no path of a task can contain it

    /// <summary>What the names of this copy's alarms begin with.</summary>
    internal string Prefix { get; }

    public WindowsSnoozeAlarms(AppPaths paths)
    {
        // Several users, and copies of the app with data folders of their own, share the folder.
        // Each must leave the alarms of the others alone.
        using var identity = WindowsIdentity.GetCurrent();
        byte[] owner = SHA256.HashData(Encoding.UTF8.GetBytes($"{identity.User}|{Path.GetFullPath(paths.DataFolder).ToUpperInvariant()}"));
        Prefix = $"{NameStart}{Convert.ToHexString(owner)[..12]}-";
    }

    /// <summary>Whether a task is an alarm, of whichever user. The app shows these nowhere.</summary>
    internal static bool Contains(string taskPath) => AlarmPath().IsMatch(taskPath);

    [GeneratedRegex(@"^\\FluentTaskScheduler Snooze\\EndSnooze-[0-9A-F]{12}-[^\\]+$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex AlarmPath();

    /// <summary>Whether a folder is the one for the alarms and has nothing else in it, so that there is nothing to show.</summary>
    internal static bool HasOnlyAlarms(TaskFolder folder)
    {
        if (!string.Equals(folder.Path, FolderPath, StringComparison.OrdinalIgnoreCase)) return false;
        try
        {
            return folder.SubFolders.Count == 0 && folder.Tasks.All(task => Contains(task.Path));
        }
        catch (Exception ex) when (ex is COMException or UnauthorizedAccessException or IOException)
        {
            // An alarm that went off has just deleted the folder.
            return true;
        }
    }

    public void Set(IReadOnlyList<SnoozeAlarm> wanted, IReadOnlySet<string> released)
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
            .Where(IsOwn)
            .ToDictionary(task => task.Name, StringComparer.OrdinalIgnoreCase);

        // An alarm only ever loses tasks that the app answers for and that no longer need it.
        var covered = new HashSet<string>(released, StringComparer.OrdinalIgnoreCase);
        IEnumerable<string> StillNeeded(ScheduledTask alarm) => TasksOf(alarm).Split(Separator).Where(path => path.Length > 0 && !covered.Contains(path));

        bool LosesTasks(SnoozeAlarm alarm) =>
            existing.TryGetValue(Prefix + alarm.Key, out ScheduledTask? set) && TasksOf(set).Split(Separator).Except(alarm.Tasks, StringComparer.OrdinalIgnoreCase).Any();

        // Those that lose tasks last: a task is in its new alarm before the old one lets go of it.
        foreach (SnoozeAlarm alarm in wanted.OrderBy(LosesTasks).ToList())
        {
            string name = Prefix + alarm.Key;
            int failuresBefore = failures.Count;
            Try(() =>
            {
                existing.Remove(name, out ScheduledTask? set);
                string tasks = string.Join(Separator, set is null ? alarm.Tasks : alarm.Tasks.Union(StillNeeded(set), StringComparer.OrdinalIgnoreCase));
                if (set is not null && TasksOf(set) == tasks && (set.Definition.Principal.RunLevel == TaskRunLevel.Highest || !IsElevated())) return;

                set?.Stop(); // one that is going off would delete the new one, which has its name
                Register(service, folder, name, alarm, tasks);
            });
            // Better the alarm from before, which may be too early, than none.
            if (failures.Count > failuresBefore) covered.ExceptWith(alarm.Tasks);
        }
        foreach ((string name, ScheduledTask old) in existing)
        {
            Try(() =>
            {
                string tasks = string.Join(Separator, StillNeeded(old));
                if (tasks == TasksOf(old)) return;

                old.Stop(); // one that is going off could enable a task that has just been snoozed again
                if (tasks.Length == 0)
                {
                    folder.DeleteTask(name, exceptionOnNotExists: false);
                    return;
                }
                TaskDefinition definition = old.Definition;
                definition.RegistrationInfo.Documentation = tasks;
                TaskRegistration.Register(folder, name, definition, TaskAccounts.CurrentUserName, password: null, TaskLogonType.InteractiveToken, TaskCreation.CreateOrUpdate);
            });
        }

        if (wanted.Count == 0 && folder.Tasks.Count == 0 && folder.SubFolders.Count == 0) Try(() => service.RootFolder.DeleteFolder(FolderName, exceptionOnNotExists: false));
        if (failures.Count > 0) throw new AggregateException("Not every alarm for the end of a snooze could be set or removed.", failures);
    }

    public IReadOnlySet<string> GetTasks()
    {
        using var service = new TaskService();
        return (service.GetFolder(FolderPath)?.Tasks ?? Enumerable.Empty<ScheduledTask>())
            .Where(IsOwn)
            .SelectMany(alarm => TasksOf(alarm).Split(Separator))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    private bool IsOwn(ScheduledTask task) => task.Name.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase);

    private static string TasksOf(ScheduledTask alarm) => alarm.Definition.RegistrationInfo.Documentation ?? "";

    private static void Register(TaskService service, TaskFolder folder, string name, SnoozeAlarm alarm, string tasks)
    {
        TaskDefinition definition = service.NewTask();
        definition.RegistrationInfo.Author = "FluentTaskScheduler";
        definition.RegistrationInfo.Description = "Ends a snooze of FluentTaskScheduler if the app does not: enables the tasks named in this task's documentation, then deletes itself.";
        definition.RegistrationInfo.Documentation = tasks;

        string user = TaskAccounts.CurrentUserName;
        if (!alarm.AtSignIn)
        {
            DateTime start = (alarm.NotBefore!.Value + HeadStart).UtcDateTime;
            definition.Triggers.Add(new TimeTrigger { StartBoundary = start, EndBoundary = start + LongestDelay });
        }
        // For a timed snooze as well: nothing runs for a user who is signed out when it ends.
        var signIn = new LogonTrigger { UserId = user, Delay = HeadStart };
        // Where both are waited for, a sign-in that comes first counts: the script then leaves the rest to the clock.
        if (!alarm.AtSignIn) signIn.StartBoundary = alarm.NotBefore!.Value.UtcDateTime;
        definition.Triggers.Add(signIn);

        definition.Actions.Add(new ExecAction(
            Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"),
            $"-NoProfile -NonInteractive -WindowStyle Hidden -Command \"{Script(name, alarm)}\""));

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
    /// The lines an alarm runs. A task that is gone needs nothing any more. They must not contain a
    /// double quote, which would end the argument they are passed in.
    /// </summary>
    internal static string Script(string alarmName, SnoozeAlarm alarm)
    {
        const string Update = "$null = $f.RegisterTaskDefinition($a.Name, $d, 4, $null, $null, 3);"; // TASK_UPDATE, TASK_LOGON_INTERACTIVE_TOKEN
        static string Boundary(DateTimeOffset moment) => moment.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);

        // Signed in, but too early: from now on this is a timed alarm like any other.
        string onlySignedIn = alarm is { AtSignIn: true, NotBefore: { } moment }
            ? $"if ([DateTimeOffset]::Now -lt [DateTimeOffset]::Parse('{Boundary(moment)}', [Globalization.CultureInfo]::InvariantCulture)) {{ "
              + $"$d.Triggers.Item(1).StartBoundary = '{Boundary(moment)}'; $t = $d.Triggers.Create(1); "
              + $"$t.StartBoundary = '{Boundary(moment + HeadStart)}'; $t.EndBoundary = '{Boundary(moment + HeadStart + LongestDelay)}'; {Update} exit }}"
            : "";

        return string.Join(' ',
            "$s = [Activator]::CreateInstance([Type]::GetTypeFromProgID('Schedule.Service')); $s.Connect();",
            $"$f = $s.GetFolder('{FolderPath}'); $a = $f.GetTask('{alarmName}'); $d = $a.Definition; $left = @();",
            onlySignedIn,
            $"foreach ($p in $d.RegistrationInfo.Documentation.Split('{Separator}')) {{",
            @"$i = $p.LastIndexOf('\');",
            "try { $s.GetFolder($p.Substring(0, [Math]::Max($i, 1))).GetTask($p.Substring($i + 1)).Enabled = $true }",
            "catch { if ($_.Exception.GetBaseException().HResult -notin -2147024894, -2147024893) { $left += $p } } }", // ERROR_FILE_NOT_FOUND, ERROR_PATH_NOT_FOUND
            $"if ($left.Count) {{ $d.RegistrationInfo.Documentation = $left -join '{Separator}';",
            "for ($i = $d.Triggers.Count; $i -ge 1; $i--) { if ($d.Triggers.Item($i).Type -ne 9) { $d.Triggers.Remove($i) } }", // all but TASK_TRIGGER_LOGON
            $"{Update} exit 1 }}",
            $"$f.DeleteTask('{alarmName}', 0);",
            $@"try {{ $s.GetFolder('\').DeleteFolder('{FolderName}', 0) }} catch {{ }}"); // refused while it holds anything else
    }

    private static bool IsElevated()
    {
        using var identity = WindowsIdentity.GetCurrent();
        return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
    }
}
