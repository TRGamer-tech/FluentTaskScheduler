using System.Reflection;
using FluentTaskScheduler.Scheduling;

namespace FluentTaskScheduler.Tests.Scheduling;

/// <summary>A draft saved some time after its task was loaded, when the task may no longer be what it was.</summary>
public class TaskDraftTests
{
    private static readonly TaskDraft Loaded = new()
    {
        Name = "Nightly",
        Triggers = [new TriggerDraft { SourceIndex = 0, Type = TriggerType.Daily, Start = new DateTime(2031, 1, 1, 8, 0, 0) }],
        Actions = [new ActionDraft { SourceIndex = 0, Path = "backup.exe" }]
    };

    public static TheoryData<string> Properties => new(typeof(TaskDraft).GetProperties().Where(property => property.CanWrite).Select(property => property.Name));

    /// <summary>For every property there is, so that one added later cannot be forgotten.</summary>
    [Theory]
    [MemberData(nameof(Properties))]
    public void WhatOneSideChanged_IsTakenFromThatSide(string name)
    {
        TaskDraft changed = WithAnother(typeof(TaskDraft).GetProperty(name)!, Loaded);
        Assert.NotEqual(Loaded, changed);

        Assert.Equal(changed, changed.Onto(now: Loaded, Loaded)); // by the user
        Assert.Equal(changed, Loaded.Onto(now: changed, Loaded)); // elsewhere
        Assert.Equal(changed, changed.Onto(now: changed, Loaded)); // the same on both sides
    }

    [Fact]
    public void WhatBothSidesChanged_IsAsTheUserWantsIt_AndTheRestStaysAsItIsNow()
    {
        TaskDraft mine = Loaded with { Description = "Mine", Hidden = true };
        TaskDraft now = Loaded with { Description = "Theirs", WakeToRun = true };

        Assert.Equal(Loaded with { Description = "Mine", Hidden = true, WakeToRun = true }, mine.Onto(now, Loaded));
    }

    [Fact]
    public void ANetwork_IsTakenWithItsOwnName()
    {
        Guid office = Guid.NewGuid(), home = Guid.NewGuid();
        TaskDraft loaded = Loaded with { NetworkId = Guid.NewGuid(), NetworkName = "Network" };

        // Both chose another network, and the user's happens to have the name the first one had.
        TaskDraft saved = (loaded with { NetworkId = home }).Onto(now: loaded with { NetworkId = office, NetworkName = "Office" }, loaded);

        Assert.Equal((home, "Network"), (saved.NetworkId, saved.NetworkName));
    }

    [Fact]
    public void TriggersOrActionsThatBothSidesChanged_AreRefused()
    {
        TaskDraft later = Loaded with { Triggers = [Loaded.Triggers[0] with { Start = new DateTime(2031, 1, 1, 9, 0, 0) }] };
        TaskDraft without = Loaded with { Triggers = [] };
        Assert.Throws<TaskChangedException>(() => later.Onto(now: without, Loaded));

        TaskDraft renamed = Loaded with { Actions = [Loaded.Actions[0] with { Path = "copy.exe" }] };
        TaskDraft twice = Loaded with { Actions = [Loaded.Actions[0], new ActionDraft { SourceIndex = 1, Path = "mail.exe" }] };
        Assert.Throws<TaskChangedException>(() => renamed.Onto(now: twice, Loaded));

        // Triggers here and actions there do not get in each other's way.
        Assert.Equal(twice with { Triggers = later.Triggers }, later.Onto(now: twice, Loaded));
    }

    private static TaskDraft WithAnother(PropertyInfo property, TaskDraft draft)
    {
        object? value = property.GetValue(draft);
        object another = value switch
        {
            string text => text + " 2",
            bool flag => !flag,
            int number => number + 1,
            TimeSpan time => time + TimeSpan.FromMinutes(7),
            Guid => Guid.NewGuid(),
            Enum => Enum.GetValues(property.PropertyType).Cast<object>().First(other => !other.Equals(value)),
            TaskAccount => TaskAccount.System,
            CompletionActions => new CompletionActions { Enabled = true, OnSuccess = [@"\Report"] },
            ValueList<string> => (ValueList<string>)["work"],
            ValueList<TriggerDraft> => ValueList<TriggerDraft>.Empty,
            ValueList<ActionDraft> => ValueList<ActionDraft>.Empty,
            _ => throw new NotSupportedException($"Say here how {property.Name} can be different.")
        };

        TaskDraft copy = draft with { };
        property.SetValue(copy, another);
        return copy;
    }
}
