using FluentTaskScheduler.Scheduling;
using Microsoft.Win32.TaskScheduler;

namespace FluentTaskScheduler.Tests.Scheduling;

/// <summary>
/// Changes triggers that are not part of a registered task, the way a change in the editor is
/// written. What Task Scheduler makes of them is for the integration tests to say.
/// </summary>
public class TaskDraftWriterTests
{
    private static readonly DateTime Start = new(2031, 5, 6, 7, 8, 0);

    private static void Change(Trigger trigger, Func<TriggerDraft, TriggerDraft> change)
    {
        TriggerDraft before = TaskDraftReader.Read(trigger, 0);
        TaskDraftWriter.Configure(trigger, change(before), before);
    }

    [Theory]
    [InlineData(WhichWeek.SecondWeek | WhichWeek.LastWeek, WhichWeek.SecondWeek, false)]
    [InlineData(WhichWeek.LastWeek, WhichWeek.FirstWeek, false)]
    [InlineData(WhichWeek.FirstWeek, WhichWeek.FirstWeek | WhichWeek.LastWeek, true)]
    public void TheLastWeekOfTheMonth_IsSwitchedOffAsWellAsOn(WhichWeek stored, WhichWeek chosen, bool last)
    {
        var trigger = new MonthlyDOWTrigger(DaysOfTheWeek.Monday, MonthsOfTheYear.AllMonths, stored) { StartBoundary = Start };

        Change(trigger, draft => draft with { Weeks = chosen });

        Assert.Equal(chosen, trigger.WeeksOfMonth);
        Assert.Equal(last, trigger.RunOnLastWeekOfMonth);
    }

    [Fact]
    public void ARepetitionTakenOff_LeavesNothingBehind()
    {
        var trigger = new DailyTrigger { StartBoundary = Start, Repetition = new RepetitionPattern(TimeSpan.FromMinutes(15), TimeSpan.FromHours(2), stopAtDurationEnd: true) };

        Change(trigger, draft => draft with { RepetitionInterval = TimeSpan.Zero });

        Assert.False(trigger.Repetition.IsSet());
    }

    [Theory]
    [InlineData(15, true)]
    [InlineData(0, false)]
    public void ATriggerOfAnotherType_KeepsWhatTheEditorDoesNotShow(int repeatsEveryMinutes, bool stopsAtTheEnd)
    {
        var daily = new DailyTrigger
        {
            StartBoundary = Start,
            Id = "Nightly",
            ExecutionTimeLimit = TimeSpan.FromMinutes(30),
            Repetition = new RepetitionPattern(TimeSpan.FromMinutes(15), TimeSpan.FromHours(2), stopAtDurationEnd: true)
        };
        TriggerDraft chosen = TaskDraftReader.Read(daily, 0) with { Type = TriggerType.Weekly, RepetitionInterval = TimeSpan.FromMinutes(repeatsEveryMinutes) };

        Trigger weekly = TaskDraftWriter.Create(chosen, TaskAccount.CurrentUser);
        TaskDraftWriter.KeepWhatEveryTypeHas(daily, weekly);

        Assert.Equal("Nightly", weekly.Id);
        Assert.Equal(TimeSpan.FromMinutes(30), weekly.ExecutionTimeLimit);
        // Without a repetition there is no end of it either.
        Assert.Equal(stopsAtTheEnd, weekly.Repetition.StopAtDurationEnd);
    }
}
