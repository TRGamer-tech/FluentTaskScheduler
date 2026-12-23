using System.Globalization;
using System.Text.RegularExpressions;
using FluentTaskScheduler.Scheduling;
using FluentTaskScheduler.Snoozing;
using FluentTaskScheduler.Tests.Support;
using Microsoft.Win32.TaskScheduler;
using ScheduledTask = Microsoft.Win32.TaskScheduler.Task;

namespace FluentTaskScheduler.Tests.Integration;

/// <summary>The alarms in the real Task Scheduler, run by it as they would be at the end of a snooze.</summary>
[Collection(SchedulerSandbox.Collection)]
public sealed class WindowsSnoozeAlarmsTests : IDisposable
{
    private static readonly DateTimeOffset InAYear = DateTimeOffset.UtcNow.AddYears(1);

    private readonly TempFolder _data = new();

    public void Dispose()
    {
        if (OperatingSystem.IsWindows()) new WindowsSnoozeAlarms(_data.Paths).Set([]);
        _data.Dispose();
    }

    private static List<ScheduledTask> Registered(TaskService service) =>
        service.RootFolder.SubFolders.FirstOrDefault(folder => folder.Path == WindowsSnoozeAlarms.FolderPath)?.Tasks.ToList() ?? [];

    /// <summary>
    /// Names with everything that means something to PowerShell or XML. One of the tasks is gone by
    /// then, which must not keep the others from being enabled.
    /// </summary>
    [SkippableFact]
    public void AnAlarmThatGoesOff_EnablesItsTasks_AndIsGone()
    {
        Skip.IfNot(OperatingSystem.IsWindows(), "needs Task Scheduler");
        using var sandbox = new SchedulerSandbox();
        TaskFolder inside = sandbox.Folder.CreateFolder("In & out");
        ScheduledTask[] tasks =
        [
            sandbox.Folder.RegisterTaskDefinition("R&D's 100% [$x] `test` äß日", SampleTasks.Simple(sandbox.Service)),
            inside.RegisterTaskDefinition("Plain", SampleTasks.Simple(sandbox.Service))
        ];
        foreach (var task in tasks) task.Enabled = false;
        string[] paths = [tasks[0].Path, sandbox.PathOf("Deleted meanwhile"), sandbox.PathOf(@"No folder\Task"), tasks[1].Path];

        new WindowsSnoozeAlarms(_data.Paths).Set([new SnoozeAlarm(InAYear, AtSignIn: false, paths.ToValueList())]);
        ScheduledTask alarm = Assert.Single(Registered(sandbox.Service));
        alarm.Run();

        bool gone = Eventually(() => Registered(sandbox.Service).Count == 0);
        Assert.True(gone, gone ? "" : $"The alarm is still there; its last result is {alarm.LastTaskResult}.");
        Assert.All(tasks, task => Assert.True(sandbox.Service.GetTask(task.Path).Enabled, $"{task.Path} is still disabled."));
        Assert.DoesNotContain(sandbox.Service.RootFolder.SubFolders, folder => folder.Path == WindowsSnoozeAlarms.FolderPath);
    }

    [SkippableFact]
    public void AnAlarm_WaitsForItsMomentAndForASignIn_OrForASignInAlone()
    {
        Skip.IfNot(OperatingSystem.IsWindows(), "needs Task Scheduler");
        using var service = new TaskService();
        var moment = new DateTimeOffset(2041, 5, 6, 12, 0, 0, TimeSpan.FromHours(2));

        new WindowsSnoozeAlarms(_data.Paths).Set(
        [
            new SnoozeAlarm(moment, AtSignIn: false, new[] { @"\A" }.ToValueList()),
            new SnoozeAlarm(null, AtSignIn: true, new[] { @"\B" }.ToValueList())
        ]);

        ScheduledTask timed = Assert.Single(Registered(service), task => task.Definition.RegistrationInfo.Documentation == @"\A");
        // With an offset, so that the alarm does not move when the time zone of the computer changes.
        string[] starts = [.. Regex.Matches(timed.Xml, "<StartBoundary>(.*?)</StartBoundary>").Select(match => match.Groups[1].Value)];
        Assert.All(starts, start => Assert.Matches(@"(Z|[+-]\d\d:\d\d)$", start));
        Assert.Equal([moment.AddMinutes(1), moment], starts.Select(start => DateTimeOffset.Parse(start, CultureInfo.InvariantCulture)));
        Assert.Equal([TaskTriggerType.Time, TaskTriggerType.Logon], timed.Definition.Triggers.Select(trigger => trigger.TriggerType));

        ScheduledTask signIn = Assert.Single(Registered(service), task => task.Definition.RegistrationInfo.Documentation == @"\B");
        var logon = Assert.IsType<LogonTrigger>(Assert.Single(signIn.Definition.Triggers));
        Assert.False(string.IsNullOrEmpty(logon.UserId), "The sign-in of any user would end the snooze.");
        Assert.All(Registered(service), task => Assert.True(task.Definition.Settings.Hidden));
    }

    [SkippableFact]
    public void SettingAlarms_ReplacesOnlyOnesOwn()
    {
        Skip.IfNot(OperatingSystem.IsWindows(), "needs Task Scheduler");
        using var service = new TaskService();
        using var otherData = new TempFolder();
        var own = new WindowsSnoozeAlarms(_data.Paths);
        var other = new WindowsSnoozeAlarms(otherData.Paths);
        SnoozeAlarm Alarm(params string[] tasks) => new(InAYear, AtSignIn: false, tasks.ToValueList());
        string[] Listed() => [.. Registered(service).Select(task => task.Definition.RegistrationInfo.Documentation).Order(StringComparer.Ordinal)];

        try
        {
            other.Set([Alarm(@"\Of another")]);
            own.Set([Alarm(@"\A")]);
            own.Set([Alarm(@"\A", @"\B")]);
            Assert.Equal([@"\A|\B", @"\Of another"], Listed());

            own.Set([]);
            Assert.Equal([@"\Of another"], Listed());
        }
        finally
        {
            other.Set([]);
        }
        Assert.DoesNotContain(service.RootFolder.SubFolders, folder => folder.Path == WindowsSnoozeAlarms.FolderPath);
    }

    [SkippableFact]
    public void TheApp_ListsNeitherTheAlarmsNorTheirFolder()
    {
        Skip.IfNot(OperatingSystem.IsWindows(), "needs Task Scheduler");
        new WindowsSnoozeAlarms(_data.Paths).Set([new SnoozeAlarm(InAYear, AtSignIn: false, new[] { @"\A" }.ToValueList())]);

        Assert.DoesNotContain(new TaskStore().GetTasks(), row => WindowsSnoozeAlarms.Contains(row.Path));
        Assert.DoesNotContain(new TaskFolders().GetFolders(), WindowsSnoozeAlarms.Contains);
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
