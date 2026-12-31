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
}
