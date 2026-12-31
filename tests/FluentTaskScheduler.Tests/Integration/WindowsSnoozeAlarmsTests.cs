using System.Globalization;
using System.Text.RegularExpressions;
using FluentTaskScheduler.Scheduling;
using FluentTaskScheduler.Snoozing;
using FluentTaskScheduler.Tests.Support;
using Microsoft.Win32.TaskScheduler;
using ScheduledTask = Microsoft.Win32.TaskScheduler.Task;

namespace FluentTaskScheduler.Tests.Integration;

/// <summary>
/// The alarms in the real Task Scheduler, run by it as they would be at the end of a snooze. The app
/// itself may have alarms of its own on the computer; these tests look past them.
/// </summary>
[Collection(SchedulerSandbox.Collection)]
public sealed class WindowsSnoozeAlarmsTests : IDisposable
{
    private static readonly DateTimeOffset InAYear = DateTimeOffset.UtcNow.AddYears(1);

    private readonly List<TempFolder> _data = [];
    private readonly List<WindowsSnoozeAlarms> _copies = [];
    private readonly HashSet<string> _tasks = new(StringComparer.OrdinalIgnoreCase);

    public void Dispose()
    {
        foreach (WindowsSnoozeAlarms copy in _copies) copy.Set([], _tasks);
        foreach (TempFolder folder in _data) folder.Dispose();
    }

    /// <summary>The alarms of a copy of the app with a data folder of its own. Skips the test where there is no Task Scheduler.</summary>
    private WindowsSnoozeAlarms NewCopy()
    {
        Skip.IfNot(OperatingSystem.IsWindows(), "needs Task Scheduler");
        _data.Add(new TempFolder());
        _copies.Add(new WindowsSnoozeAlarms(_data[^1].Paths));
        return _copies[^1];
    }

    private SnoozeAlarm Alarm(DateTimeOffset? notBefore, bool atSignIn, params string[] tasks)
    {
        _tasks.UnionWith(tasks);
        return new SnoozeAlarm(notBefore, atSignIn, tasks.ToValueList());
    }

    private void Set(WindowsSnoozeAlarms copy, params SnoozeAlarm[] alarms) => copy.Set(alarms, _tasks);

    private static List<ScheduledTask> AllRegistered(TaskService service) =>
        service.RootFolder.SubFolders.FirstOrDefault(folder => folder.Path == WindowsSnoozeAlarms.FolderPath)?.Tasks.ToList() ?? [];

    private static List<ScheduledTask> Registered(TaskService service, WindowsSnoozeAlarms copy) =>
        AllRegistered(service).Where(task => task.Name.StartsWith(copy.Prefix, StringComparison.Ordinal)).ToList();

    private static string TasksOf(ScheduledTask alarm) => alarm.Definition.RegistrationInfo.Documentation;

    /// <summary>
    /// Names with everything that means something to PowerShell or XML. One of the tasks is gone by
    /// then, which must not keep the others from being enabled.
    /// </summary>
    [SkippableFact]
    public void AnAlarmThatGoesOff_EnablesItsTasks_AndIsGone()
    {
        var copy = NewCopy();
        using var sandbox = new SchedulerSandbox();
        TaskFolder inside = sandbox.Folder.CreateFolder("In & out");
        ScheduledTask[] tasks =
        [
            sandbox.Folder.RegisterTaskDefinition("R&D's 100% [$x] `test` äß日", SampleTasks.Simple(sandbox.Service)),
            inside.RegisterTaskDefinition("Plain", SampleTasks.Simple(sandbox.Service))
        ];
        foreach (var task in tasks) task.Enabled = false;

        Set(copy, Alarm(InAYear, false, tasks[0].Path, sandbox.PathOf("Deleted meanwhile"), sandbox.PathOf(@"No folder\Task"), tasks[1].Path));
        Assert.Single(Registered(sandbox.Service, copy)).Run();

        Assert.True(Eventually(() => Registered(sandbox.Service, copy).Count == 0), "The alarm is still there.");
        Assert.All(tasks, task => Assert.True(sandbox.Service.GetTask(task.Path).Enabled, $"{task.Path} is still disabled."));
        if (AllRegistered(sandbox.Service).Count == 0)
            Assert.DoesNotContain(sandbox.Service.RootFolder.SubFolders, folder => folder.Path == WindowsSnoozeAlarms.FolderPath);
    }

    /// <summary>What it has enabled is the user's again: it must not enable that a second time.</summary>
    [SkippableFact]
    public void AnAlarmThatCannotEnableATask_StaysForThatOneAlone_AndWaitsForTheNextSignIn()
    {
        var copy = NewCopy();
        using var sandbox = new SchedulerSandbox();
        ScheduledTask task = sandbox.Folder.RegisterTaskDefinition("Fine", SampleTasks.Simple(sandbox.Service));
        task.Enabled = false;
        string impossible = sandbox.PathOf(new string('x', 400)); // refused for its length, which is not the same as not there

        Set(copy, Alarm(InAYear, false, task.Path, impossible));
        Assert.Single(Registered(sandbox.Service, copy)).Run();

        Assert.True(Eventually(() => Registered(sandbox.Service, copy) is [var left] && TasksOf(left) == impossible), "The alarm does not stay for the task it could not enable.");
        Assert.Equal([impossible], copy.GetTasks());
        Assert.True(sandbox.Service.GetTask(task.Path).Enabled);
        Assert.IsType<LogonTrigger>(Assert.Single(Assert.Single(Registered(sandbox.Service, copy)).Definition.Triggers));
    }

    [SkippableFact]
    public void AnAlarm_WaitsForItsMomentAndForASignIn_OrForASignInAlone()
    {
        var copy = NewCopy();
        using var service = new TaskService();
        var moment = new DateTimeOffset(2041, 5, 6, 12, 0, 0, TimeSpan.FromHours(2));

        Set(copy, Alarm(moment, false, @"\A"), Alarm(null, true, @"\B"));

        ScheduledTask timed = Assert.Single(Registered(service, copy), task => TasksOf(task) == @"\A");
        AssertStarts(timed, moment.AddMinutes(1), moment);
        AssertIsMadeUpFor(timed);
        Assert.Equal([TaskTriggerType.Time, TaskTriggerType.Logon], timed.Definition.Triggers.Select(trigger => trigger.TriggerType));

        ScheduledTask signIn = Assert.Single(Registered(service, copy), task => TasksOf(task) == @"\B");
        var logon = Assert.IsType<LogonTrigger>(Assert.Single(signIn.Definition.Triggers));
        Assert.False(string.IsNullOrEmpty(logon.UserId), "The sign-in of any user would end the snooze.");
        Assert.All(Registered(service, copy), task => Assert.True(task.Definition.Settings.Hidden));
    }

    /// <summary>One snooze lasts until a sign-in, another one for the same task until a moment, and the sign-in comes first.</summary>
    [SkippableFact]
    public void AnAlarmForBoth_WaitsForItsMoment_OnceTheUserHasSignedIn()
    {
        var copy = NewCopy();
        using var sandbox = new SchedulerSandbox();
        ScheduledTask task = sandbox.Folder.RegisterTaskDefinition("Held twice", SampleTasks.Simple(sandbox.Service));
        task.Enabled = false;
        var moment = new DateTimeOffset(2041, 5, 6, 12, 0, 0, TimeSpan.FromHours(2));

        Set(copy, Alarm(moment, true, task.Path));
        ScheduledTask alarm = Assert.Single(Registered(sandbox.Service, copy));
        Assert.IsType<LogonTrigger>(Assert.Single(alarm.Definition.Triggers));
        alarm.Run(); // as the sign-in would

        Assert.True(Eventually(() => Registered(sandbox.Service, copy) is [{ Definition.Triggers.Count: 2 }]), "The alarm does not wait for its moment after the sign-in.");
        AssertStarts(Assert.Single(Registered(sandbox.Service, copy)), moment, moment.AddMinutes(1));
        AssertIsMadeUpFor(Assert.Single(Registered(sandbox.Service, copy)));
        Assert.False(sandbox.Service.GetTask(task.Path).Enabled, "The sign-in alone ended the snooze.");
    }

    [SkippableFact]
    public void SettingAlarms_ReplacesOnlyOnesOwn_AndOnlyThoseOfTasksItAnswersFor()
    {
        WindowsSnoozeAlarms own = NewCopy(), other = NewCopy();
        using var service = new TaskService();
        string[] Listed(WindowsSnoozeAlarms copy) => [.. Registered(service, copy).Select(TasksOf).Order(StringComparer.Ordinal)];

        Set(other, Alarm(InAYear, false, @"\Of another"));
        Set(own, Alarm(InAYear, false, @"\A"));
        Set(own, Alarm(InAYear, false, @"\A", @"\B"));
        Assert.Equal([@"\A|\B"], Listed(own));
        Assert.Equal([@"\A", @"\B"], own.GetTasks().Order(StringComparer.Ordinal));

        // B is not released: it stays, also in an alarm that takes the place of the old one.
        own.Set([Alarm(InAYear, false, @"\C")], new HashSet<string> { @"\A", @"\C" });
        Assert.Equal([@"\C|\B"], Listed(own));
        own.Set([], new HashSet<string> { @"\C" });
        Assert.Equal([@"\B"], Listed(own));

        Set(own);
        Assert.Empty(Listed(own));
        Assert.Empty(own.GetTasks());
        Assert.Equal([@"\Of another"], Listed(other));
    }

    /// <summary>Its new alarm is due so late that there is no minute left after it, which is one way to be refused.</summary>
    [SkippableFact]
    public void ATaskWhoseNewAlarmIsRefused_KeepsTheOneItHas()
    {
        var copy = NewCopy();
        using var service = new TaskService();
        Set(copy, Alarm(InAYear, false, @"\A", @"\B"));

        Assert.Throws<AggregateException>(() => Set(copy, Alarm(InAYear, false, @"\B"), Alarm(DateTimeOffset.MaxValue, false, @"\A")));

        Assert.Equal([@"\A", @"\B"], TasksOf(Assert.Single(Registered(service, copy))).Split('|').Order(StringComparer.Ordinal));
    }

    [SkippableFact]
    public void TheApp_ListsNoAlarms_ButWhateverElseIsInTheirFolder()
    {
        var copy = NewCopy();
        using var service = new TaskService();
        Set(copy, Alarm(InAYear, false, @"\A"));
        bool folderIsListed = new TaskFolders().GetFolders().Contains(WindowsSnoozeAlarms.FolderPath);
        Assert.Equal(AllRegistered(service).Any(task => !WindowsSnoozeAlarms.Contains(task.Path)), folderIsListed);
        Assert.DoesNotContain(new TaskStore().GetTasks(), row => WindowsSnoozeAlarms.Contains(row.Path));

        string name = "FtsTests_" + Guid.NewGuid().ToString("N")[..8], path = TaskPaths.Combine(WindowsSnoozeAlarms.FolderPath, name);
        TaskFolder folder = service.GetFolder(WindowsSnoozeAlarms.FolderPath);
        folder.RegisterTaskDefinition(name, SampleTasks.Simple(service));
        try
        {
            Assert.Contains(new TaskStore().GetTasks(), row => row.Path == path);
            Assert.Contains(WindowsSnoozeAlarms.FolderPath, new TaskFolders().GetFolders());
        }
        finally
        {
            folder.DeleteTask(name);
        }
    }

    /// <summary>With an offset, so that the alarm does not move when the time zone of the computer changes.</summary>
    private static void AssertStarts(ScheduledTask alarm, params DateTimeOffset[] expected)
    {
        string[] starts = [.. Regex.Matches(alarm.Xml, "<StartBoundary>(.*?)</StartBoundary>").Select(match => match.Groups[1].Value)];
        Assert.All(starts, start => Assert.Matches(@"(Z|[+-]\d\d:\d\d)$", start));
        Assert.Equal(expected, starts.Select(start => DateTimeOffset.Parse(start, CultureInfo.InvariantCulture)));
    }

    /// <summary>Of the starts that the computer slept through, Windows makes up for those of a trigger that has an end.</summary>
    private static void AssertIsMadeUpFor(ScheduledTask alarm)
    {
        Assert.True(alarm.Definition.Settings.StartWhenAvailable);
        TimeTrigger trigger = Assert.Single(alarm.Definition.Triggers.OfType<TimeTrigger>());
        Assert.InRange(trigger.EndBoundary, trigger.StartBoundary.AddDays(300), trigger.StartBoundary.AddDays(400));
    }

    private static bool Eventually(Func<bool> condition)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        while (clock.Elapsed < TimeSpan.FromSeconds(60))
        {
            if (condition()) return true;
            Thread.Sleep(250);
        }
        return false;
    }
}
