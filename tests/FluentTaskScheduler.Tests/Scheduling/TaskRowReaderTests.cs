using FluentTaskScheduler.Scheduling;
using Microsoft.Win32.TaskScheduler;

namespace FluentTaskScheduler.Tests.Scheduling;

/// <summary>Judges triggers that are not part of a registered task. Whole tasks are read by the tests of the store, on Windows.</summary>
public class TaskRowReaderTests
{
    private static Trigger Daily(bool enabled) => new DailyTrigger { Enabled = enabled };
    private static Trigger Once(bool enabled) => new TimeTrigger { Enabled = enabled };
    private static Trigger AtLogon(bool enabled) => new LogonTrigger { Enabled = enabled };

    private static Trigger AtLogonAndEveryHour(bool enabled)
    {
        var trigger = new LogonTrigger { Enabled = enabled };
        trigger.Repetition.Interval = TimeSpan.FromHours(1);
        return trigger;
    }

    [Fact]
    public void TheSchedulesOfATask_AreOff_WhenEveryTriggerThatGoesByTheClockIs()
    {
        Assert.True(TaskRowReader.AllSchedulesAreOff([Daily(false)]));
        Assert.True(TaskRowReader.AllSchedulesAreOff([Daily(false), Once(false)]));
        Assert.True(TaskRowReader.AllSchedulesAreOff([Daily(false), AtLogon(true)]));
    }

    [Fact]
    public void TheSchedulesOfATask_AreNotOff_WhileOneIsOn_OrWhereThereIsNone()
    {
        Assert.False(TaskRowReader.AllSchedulesAreOff([Daily(true)]));
        Assert.False(TaskRowReader.AllSchedulesAreOff([Daily(false), Once(true)]));
        Assert.False(TaskRowReader.AllSchedulesAreOff([Daily(false), AtLogonAndEveryHour(true)]));
        Assert.False(TaskRowReader.AllSchedulesAreOff([AtLogon(false)]));
        Assert.False(TaskRowReader.AllSchedulesAreOff([]));
    }
}
