using FluentTaskScheduler.Scheduling;
using FluentTaskScheduler.Snoozing;
using FluentTaskScheduler.Tests.Support;

namespace FluentTaskScheduler.Tests.Snoozing;

/// <summary>Which alarms the service has Windows hold, for snoozes that end while the app is closed.</summary>
public sealed class SnoozeAlarmTests : SnoozeTestBase
{
    private const string Backup = @"\Backup";
    private const string Weekly = @"\Reports\Weekly";

    private static SnoozeAlarm At(double minutes, params string[] tasks) => new(Start.AddMinutes(minutes), AtSignIn: false, tasks.ToValueList());
    private static SnoozeAlarm AtSignIn(params string[] tasks) => new(null, AtSignIn: true, tasks.ToValueList());

    [Fact]
    public async Task ASnoozedTask_HasAnAlarmForTheEnd_WhichGoesWhenTheAppEndsTheSnooze()
    {
        Store.Add(Backup);
        var snooze = await StartedService();

        await snooze.SnoozeTaskAsync(Backup, After(30));
        Assert.Equal([At(30, Backup)], Alarms.Current);

        AdvanceMinutes(30);
        Assert.True(Store.IsEnabled(Backup));
        Assert.Empty(Alarms.Current);
    }

    [Fact]
    public async Task TheAlarmIsSet_BeforeTheTaskIsDisabled()
    {
        Store.Add(Backup);
        var snooze = await StartedService();
        IReadOnlyList<SnoozeAlarm>? whenDisabled = null;
        Store.Before = (_, _) => whenDisabled ??= Alarms.Current;

        await snooze.SnoozeTaskAsync(Backup, After(30));

        Assert.Equal([At(30, Backup)], whenDisabled!);
    }

    [Fact]
    public async Task ResumingEarly_TakesTheAlarmBack()
    {
        Store.Add(Backup).Add(Weekly);
        var snooze = await StartedService();
        await snooze.SnoozeTaskAsync(Backup, After(30));
        await snooze.SnoozeTaskAsync(Weekly, After(60));
        Assert.Equal([At(30, Backup), At(60, Weekly)], Alarms.Current);

        await snooze.ResumeTaskAsync(Backup);

        Assert.Equal([At(60, Weekly)], Alarms.Current);
    }

    [Fact]
    public async Task AnotherEnd_MovesTheAlarm()
    {
        Store.Add(Backup);
        var snooze = await StartedService();
        await snooze.SnoozeTaskAsync(Backup, After(30));

        await snooze.SnoozeTaskAsync(Backup, After(90));
        Assert.Equal([At(90, Backup)], Alarms.Current);

        await snooze.SnoozeTaskAsync(Backup, SnoozeEnd.AtRestart);
        Assert.Equal([AtSignIn(Backup)], Alarms.Current);
    }

    [Fact]
    public async Task ATaskThatMoves_IsNamedByItsNewPath()
    {
        Store.Add(Backup).Add(Weekly);
        var snooze = await StartedService();
        await snooze.SnoozeTaskAsync(Backup, After(30));
        await snooze.SnoozeTaskAsync(Weekly, After(30));

        Store.Move(Backup, @"\Old\Backup");
        await snooze.TaskMovedAsync(Backup, @"\Old\Backup");
        Store.Move(Weekly, @"\Papers\Weekly");
        await snooze.FolderMovedAsync(@"\Reports", @"\Papers");

        Assert.Equal([At(30, @"\Old\Backup", @"\Papers\Weekly")], Alarms.Current);
    }

    [Fact]
    public async Task TheSnoozeOfAllTasks_HasOneAlarmForAllItDisables_AndNoneIfItDisablesNothing()
    {
        Store.Add(Backup).Add(Weekly).Add(@"\Off", enabled: false);
        var snooze = await StartedService();

        await snooze.SnoozeAllAsync(After(30));
        Assert.Empty(Alarms.Current);

        SuspendTriggers();
        await snooze.SnoozeAllAsync(After(30));
        Assert.Equal([At(30, Backup, Weekly)], Alarms.Current);

        await snooze.ResumeAllAsync();
        Assert.Empty(Alarms.Current);
    }

    [Fact]
    public async Task ATaskHeldByTwoSnoozes_IsDueWhenTheLaterOneIsOver()
    {
        Store.Add(Backup).Add(Weekly);
        SuspendTriggers();
        var snooze = await StartedService();
        await snooze.SnoozeTaskAsync(Backup, After(60));

        await snooze.SnoozeAllAsync(After(30));
        Assert.Equal([At(60, Backup), At(30, Weekly)], Alarms.Current);

        // At the first sign-in from then on: before, the snooze of its own goes on; without a sign-in, the other.
        await snooze.SnoozeAllAsync(SnoozeEnd.AtRestart);
        Assert.Equal([new SnoozeAlarm(Start.AddMinutes(60), AtSignIn: true, new[] { Backup }.ToValueList()), AtSignIn(Weekly)], Alarms.Current);
    }

    [Fact]
    public async Task ATaskThatWindowsKeepsEnabled_IsNotInTheAlarm()
    {
        Store.Add(Backup).Add(Weekly);
        Store.Protected.Add(Weekly);
        SuspendTriggers();
        var snooze = await StartedService();

        await snooze.SnoozeAllAsync(After(30));

        Assert.Equal([At(30, Backup)], Alarms.Current);
    }

    [Fact]
    public async Task AtItsStart_TheAppSetsTheAlarmsOfTheSnoozesThatGoOn_AndRemovesTheOthers()
    {
        Store.Add(Backup).Add(Weekly);
        var before = await StartedService();
        await before.SnoozeTaskAsync(Backup, After(30));
        await before.SnoozeTaskAsync(Weekly, After(60));
        before.Dispose();
        Time.ShiftClock(TimeSpan.FromMinutes(40));
        int changes = Alarms.Changes;

        await StartedService();

        Assert.True(Alarms.Changes > changes);
        Assert.Equal([At(60, Weekly)], Alarms.Current);
    }

    /// <summary>The alarm has enabled the task while the app was closed, and the app finds its record of the snooze.</summary>
    [Fact]
    public async Task AfterAnAlarmHasEndedTheSnooze_TheAppHasNothingLeftToDo()
    {
        Store.Add(Backup);
        var before = await StartedService();
        await before.SnoozeTaskAsync(Backup, After(30));
        before.Dispose();
        Time.ShiftClock(TimeSpan.FromMinutes(40));
        Store.SetEnabled(Backup, true);

        var snooze = await StartedService();

        Assert.True(Store.IsEnabled(Backup));
        Assert.Equal(new SnoozeState(), snooze.State);
    }

    [Fact]
    public async Task WithoutAlarms_ASnoozeWorksAsBefore_AndTheyAreTriedAgain()
    {
        Store.Add(Backup).Add(Weekly);
        var snooze = await StartedService();
        Alarms.Fails = new TaskAccessDeniedException(@"\FluentTaskScheduler Snooze", new UnauthorizedAccessException());

        Assert.Equal(SnoozeTaskOutcome.Snoozed, await snooze.SnoozeTaskAsync(Backup, After(30)));
        Assert.False(Store.IsEnabled(Backup));

        Alarms.Fails = null;
        await snooze.SnoozeTaskAsync(Weekly, After(60));
        Assert.Equal([At(30, Backup), At(60, Weekly)], Alarms.Current);

        AdvanceMinutes(30);
        Assert.True(Store.IsEnabled(Backup));
    }

    /// <summary>The app may lack the rights that the alarm has, or whatever failed is over by then.</summary>
    [Fact]
    public async Task IfTheAppCannotEnableATask_ItsAlarmStays_UntilTheAppCan()
    {
        Store.Add(Backup);
        var snooze = await StartedService();
        await snooze.SnoozeTaskAsync(Backup, After(30));
        Store.Protected.Add(Backup);

        AdvanceMinutes(30);
        Assert.Equal(Backup, Assert.Single(snooze.State.PendingRestores).TaskPath);
        Assert.Equal([At(30, Backup)], Alarms.Current);

        Store.Protected.Clear();
        await snooze.RetryRestoresAsync();
        Assert.True(Store.IsEnabled(Backup));
        Assert.Empty(Alarms.Current);
    }

    /// <summary>What Windows does when an alarm is due. It has the rights the app had when it set the alarm, and may lack by now.</summary>
    private void TheAlarmEnables(string task)
    {
        Store.Add(task, enabled: true);
        Alarms.Set([], new HashSet<string> { task });
    }

    /// <summary>As for a task of the system, when the app runs without administrator rights.</summary>
    private void NothingMayBeDoneWith(string task, bool notEvenRead)
    {
        Store.Protected.Add(task);
        if (notEvenRead) Store.ReadingFails = new TaskAccessDeniedException(task, new UnauthorizedAccessException());
    }

    /// <summary>
    /// Whether a task is enabled cannot be told if it may not be read. But an alarm lets go of a task
    /// only once it is.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ATaskTheAppCouldNotEnable_IsReported_UntilItsAlarmHasEnabledIt(bool notEvenRead)
    {
        Store.Add(Backup);
        var snooze = await StartedService();
        await snooze.SnoozeTaskAsync(Backup, After(180));
        NothingMayBeDoneWith(Backup, notEvenRead);

        // Ended early, so that the alarm is not due for hours.
        await snooze.ResumeTaskAsync(Backup);
        for (int minute = 0; minute < 181; minute++) AdvanceMinutes(1);
        Assert.Equal(Backup, Assert.Single(snooze.State.PendingRestores).TaskPath);

        TheAlarmEnables(Backup);
        AdvanceMinutes(1);

        Assert.Equal(new SnoozeState(), snooze.State);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ATaskThatWasEnabledByItsAlarmWhileTheAppWasClosed_IsNotReportedAtTheNextStart(bool notEvenRead)
    {
        Store.Add(Backup);
        var before = await StartedService();
        await before.SnoozeTaskAsync(Backup, After(30));
        before.Dispose();
        Time.ShiftClock(TimeSpan.FromMinutes(40));
        TheAlarmEnables(Backup);
        NothingMayBeDoneWith(Backup, notEvenRead);

        var snooze = await StartedService();

        Assert.Equal(new SnoozeState(), snooze.State);
    }

    /// <summary>Then there is none that could have enabled the task, and the app's record is all there is.</summary>
    [Fact]
    public async Task ATaskThatNeverHadAnAlarm_StaysReported_UntilTheAppCanEnableIt()
    {
        Store.Add(Backup);
        var before = await StartedService();
        Alarms.Fails = new InvalidOperationException("Something on this computer forbids it.");
        await before.SnoozeTaskAsync(Backup, After(30));
        Alarms.Fails = null;
        NothingMayBeDoneWith(Backup, notEvenRead: true);
        AdvanceMinutes(35);
        before.Dispose();

        var snooze = await StartedService();
        AdvanceMinutes(5);
        Assert.Equal(Backup, Assert.Single(snooze.State.PendingRestores).TaskPath);

        Store.Protected.Clear();
        Store.ReadingFails = null;
        await snooze.RetryRestoresAsync();
        Assert.True(Store.IsEnabled(Backup));
        Assert.Equal(new SnoozeState(), snooze.State);
    }

    /// <summary>Somebody has deleted the alarm. What can be seen of the task counts for more than what its alarm would have done.</summary>
    [Fact]
    public async Task ATaskThatIsStillDisabledOnceItsAlarmIsGone_StaysReported()
    {
        Store.Add(Backup);
        var snooze = await StartedService();
        await snooze.SnoozeTaskAsync(Backup, After(30));
        NothingMayBeDoneWith(Backup, notEvenRead: false);
        AdvanceMinutes(30);

        Alarms.Set([], new HashSet<string> { Backup });
        AdvanceMinutes(5);

        Assert.Equal(Backup, Assert.Single(snooze.State.PendingRestores).TaskPath);
    }

    /// <summary>Should its alarm only be out of sight, that still has to enable it.</summary>
    [Fact]
    public async Task ATaskThatIsNoLongerReported_ThoughItCannotBeRead_StaysInItsAlarm()
    {
        Store.Add(Backup);
        var snooze = await StartedService();
        await snooze.SnoozeTaskAsync(Backup, After(30));
        NothingMayBeDoneWith(Backup, notEvenRead: true);
        Alarms.OutOfSight = true;

        AdvanceMinutes(30);
        Assert.Equal(new SnoozeState(), snooze.State);
        Assert.Equal([At(30, Backup)], Alarms.Current);
    }

    [Fact]
    public async Task WhileWindowsDoesNotTellWhichAlarmsAreLeft_ATaskStaysReported()
    {
        Store.Add(Backup);
        var snooze = await StartedService();
        await snooze.SnoozeTaskAsync(Backup, After(30));
        NothingMayBeDoneWith(Backup, notEvenRead: true);
        AdvanceMinutes(30);
        TheAlarmEnables(Backup);

        Alarms.Fails = new InvalidOperationException("Task Scheduler does not answer.");
        AdvanceMinutes(1);
        Assert.Single(snooze.State.PendingRestores);

        Alarms.Fails = null;
        AdvanceMinutes(1);
        Assert.Equal(new SnoozeState(), snooze.State);
    }

    /// <summary>
    /// A task that was snoozed as administrator can look deleted to the app without those rights.
    /// The alarm has them, and for a task that is really gone it has nothing to do.
    /// </summary>
    [Fact]
    public async Task ATaskThatIsNotFoundWhenItsSnoozeEnds_StaysInItsAlarm()
    {
        Store.Add(Backup).Add(Weekly);
        SuspendTriggers();
        var snooze = await StartedService();
        await snooze.SnoozeAllAsync(After(30));
        Store.Delete(Weekly);

        AdvanceMinutes(30);
        Assert.True(Store.IsEnabled(Backup));
        Assert.Equal([At(30, Weekly)], Alarms.Current);

        // Nor do the next changes take it out, as long as the task is not there.
        await snooze.SnoozeTaskAsync(Backup, After(60));
        await snooze.ResumeTaskAsync(Backup);
        Assert.Equal([At(30, Weekly)], Alarms.Current);

        Store.Add(Weekly);
        await snooze.SnoozeTaskAsync(Weekly, After(60));
        Assert.Equal([At(90, Weekly)], Alarms.Current);
        AdvanceMinutes(60);
        Assert.Empty(Alarms.Current);
    }

    [Fact]
    public async Task ATaskThatIsNotFoundWhenTheSnoozeIsEndedEarly_StaysInItsAlarm()
    {
        Store.Add(Backup).Add(Weekly);
        SuspendTriggers();
        var snooze = await StartedService();
        await snooze.SnoozeAllAsync(After(30));
        Store.Delete(Weekly);

        await snooze.ResumeAllAsync();

        Assert.Equal([At(30, Weekly)], Alarms.Current);
    }

    /// <summary>The app starts with Windows, without the rights it had when it snoozed the tasks, and is faster than the alarm.</summary>
    [Fact]
    public async Task ATaskThatIsNotFoundAtTheNextStart_StaysInItsAlarm()
    {
        Store.Add(Backup).Add(Weekly);
        SuspendTriggers();
        var before = await StartedService();
        await before.SnoozeAllAsync(SnoozeEnd.AtRestart);
        before.Dispose();
        Store.Delete(Weekly);
        Session.Id = "session-2";

        await StartedService();

        Assert.True(Store.IsEnabled(Backup));
        Assert.Equal([AtSignIn(Weekly)], Alarms.Current);
    }

    /// <summary>The alarms are set before the tasks are changed, and only then does it show that one cannot be enabled.</summary>
    [Fact]
    public async Task ATaskThatANewSnoozeLeavesOut_StaysInItsAlarm_UntilItIsEnabled()
    {
        Store.Add(Backup).Add(Weekly);
        SuspendTriggers();
        var snooze = await StartedService();
        await snooze.SnoozeAllAsync(After(30));
        Store.Protected.Add(Backup);

        Settings.Update(settings => settings with { SnoozeSuspendsScheduledTasks = false });
        await snooze.SnoozeAllAsync(After(60));

        Assert.True(Store.IsEnabled(Weekly));
        Assert.Equal(Backup, Assert.Single(snooze.State.PendingRestores).TaskPath);
        Assert.Equal([At(30, Backup)], Alarms.Current);
    }

    /// <summary>The app died while it disabled the tasks, so that its record does not say which of them it got to.</summary>
    [Fact]
    public async Task ATaskThatIsNotFoundWhenAnInterruptedSnoozeIsFinished_StaysInItsAlarm()
    {
        Store.Add(Backup).Add(Weekly);
        SuspendTriggers();
        var before = await StartedService();
        var left = DieAtChange(2);
        await before.SnoozeAllAsync(After(30));
        before.Dispose();
        Assert.False(left.Store.IsEnabled(Backup));
        left.Store.Delete(Backup);

        await NewService(left.Folder, left.Store).StartAsync();

        Assert.Equal([At(30, Weekly, Backup)], Alarms.Current);
    }

    /// <summary>The alarm is then the only thing left that knows of the disabled task.</summary>
    [Fact]
    public async Task IfTheRecordOfASnoozeIsLost_ItsAlarmStays_NextToNewOnes()
    {
        Store.Add(Backup).Add(Weekly);
        var before = await StartedService();
        await before.SnoozeTaskAsync(Backup, After(30));
        before.Dispose();
        File.WriteAllText(StateFile, "{ damaged");

        var snooze = await StartedService();
        await snooze.SnoozeTaskAsync(Weekly, After(60));
        Assert.Equal([At(60, Weekly), At(30, Backup)], Alarms.Current);

        await snooze.ResumeTaskAsync(Weekly);
        Assert.Equal([At(30, Backup)], Alarms.Current);
    }

    [Fact]
    public async Task IfTheRecordOfASnoozeIsLost_ANewOneWithTheSameEnd_KeepsWhatItsAlarmWasFor()
    {
        Store.Add(Backup).Add(Weekly);
        var before = await StartedService();
        await before.SnoozeTaskAsync(Backup, SnoozeEnd.AtRestart);
        before.Dispose();
        File.WriteAllText(StateFile, "{ damaged");

        var snooze = await StartedService();
        await snooze.SnoozeTaskAsync(Weekly, SnoozeEnd.AtRestart);
        Assert.Equal([AtSignIn(Weekly, Backup)], Alarms.Current);

        await snooze.ResumeTaskAsync(Weekly);
        Assert.Equal([AtSignIn(Backup)], Alarms.Current);
    }

    /// <summary>The other task may be snoozed again by the time the alarm goes off.</summary>
    [Fact]
    public async Task AnAlarmThatStaysForOneTask_LosesTheOthers()
    {
        Store.Add(Backup).Add(Weekly);
        var snooze = await StartedService();
        await snooze.SnoozeTaskAsync(Backup, After(30));
        await snooze.SnoozeTaskAsync(Weekly, After(30));
        Store.Protected.Add(Backup);

        AdvanceMinutes(30);

        Assert.True(Store.IsEnabled(Weekly));
        Assert.Equal([At(30, Backup)], Alarms.Current);
    }

    /// <summary>An app that dies between the two leaves no alarm behind that ends the snooze too early.</summary>
    [Fact]
    public async Task ALaterEnd_IsWithWindows_BeforeItIsOnRecord()
    {
        Store.Add(Backup);
        var snooze = await StartedService();
        await snooze.SnoozeTaskAsync(Backup, After(30));
        string? onRecord = null;
        Alarms.Setting = () => onRecord ??= File.ReadAllText(StateFile);

        await snooze.SnoozeTaskAsync(Backup, After(90));

        Assert.Contains("09:30:00", onRecord);
        Assert.Equal([At(90, Backup)], Alarms.Current);
    }

    /// <summary>The lines are passed in double quotes, on a command line that may not exceed 8191 characters everywhere.</summary>
    [Fact]
    public void WhatAnAlarmRuns_FitsOnItsCommandLine()
    {
        string script = WindowsSnoozeAlarms.Script("EndSnooze-0123456789AB-SignIn-20260310T090000000Z", new SnoozeAlarm(Start, AtSignIn: true, [Backup]));

        Assert.DoesNotContain('"', script);
        Assert.DoesNotContain('\n', script);
        Assert.InRange(script.Length, 1, 4000);
    }

    /// <summary>Windows starts an alarm that the computer slept through later on, but only if its trigger has an end.</summary>
    [Fact]
    public void TheMomentAnAlarmGoesOnToWaitFor_HasAnEnd()
    {
        string script = WindowsSnoozeAlarms.Script("EndSnooze-0123456789AB-SignIn-20260310T090000000Z", new SnoozeAlarm(Start, AtSignIn: true, [Backup]));

        Assert.Contains("$t.StartBoundary = '2026-03-10T09:01:00Z'; $t.EndBoundary = '2027-03-10T09:01:00Z';", script);
    }
}
