using Microsoft.Win32.TaskScheduler;
using TaskAction = Microsoft.Win32.TaskScheduler.Action;

namespace FluentTaskScheduler.Scheduling;

/// <summary>
/// Writes a <see cref="TaskDraft"/> onto a task definition.
///
/// When the definition belongs to an existing task, only what differs from the draft the
/// editor started with (the baseline) is written. A task definition holds far more than the
/// editor shows, and several of the values it does show are simplified on the way in; writing
/// everything back would quietly change settings nobody touched.
/// </summary>
internal static class TaskDraftWriter
{
    /// <summary>How long an expired task is kept when "delete when expired" is switched on here. Matches Task Scheduler's own default.</summary>
    private static readonly TimeSpan DeleteExpiredAfter = TimeSpan.FromDays(30);

    /// <param name="draft">The task as it should be.</param>
    /// <param name="baseline">The task as it was read from <paramref name="definition"/>; null for a new task.</param>
    /// <param name="definition">The definition to change: the existing task's, or an empty one.</param>
    public static void Apply(TaskDraft draft, TaskDraft? baseline, TaskDefinition definition)
    {
        if (baseline is null
            || draft.Description != baseline.Description
            || draft.Category != baseline.Category
            || !draft.Tags.SequenceEqual(baseline.Tags)
            || draft.CompletionActions != baseline.CompletionActions)
        {
            definition.RegistrationInfo.Description =
                TaskMetadata.Combine(draft.Description, draft.Category, draft.Tags, draft.CompletionActions);
        }

        if (draft.Author != baseline?.Author) definition.RegistrationInfo.Author = draft.Author;
        if (draft.HighestPrivileges != baseline?.HighestPrivileges)
            definition.Principal.RunLevel = draft.HighestPrivileges ? TaskRunLevel.Highest : TaskRunLevel.LUA;

        var settings = definition.Settings;
        if (draft.Enabled != baseline?.Enabled) settings.Enabled = draft.Enabled;
        if (draft.Hidden != baseline?.Hidden) settings.Hidden = draft.Hidden;

        if (draft.RunOnlyIfIdle != baseline?.RunOnlyIfIdle) settings.RunOnlyIfIdle = draft.RunOnlyIfIdle;
        // The duration belongs to the idle condition. While that is off, the validator does not
        // check it and nothing here writes it: Task Scheduler would refuse less than a minute.
        if (draft.RunOnlyIfIdle && draft.IdleDuration != baseline?.IdleDuration) settings.IdleSettings.IdleDuration = draft.IdleDuration;
        if (draft.StopOnIdleEnd != baseline?.StopOnIdleEnd) settings.IdleSettings.StopOnIdleEnd = draft.StopOnIdleEnd;
        if (draft.RunOnlyOnAcPower != baseline?.RunOnlyOnAcPower) settings.DisallowStartIfOnBatteries = draft.RunOnlyOnAcPower;
        if (draft.StopOnBattery != baseline?.StopOnBattery) settings.StopIfGoingOnBatteries = draft.StopOnBattery;
        if (draft.RunOnlyIfNetwork != baseline?.RunOnlyIfNetwork) settings.RunOnlyIfNetworkAvailable = draft.RunOnlyIfNetwork;
        if (draft.NetworkId != baseline?.NetworkId || draft.NetworkName != baseline?.NetworkName)
        {
            settings.NetworkSettings.Id = draft.NetworkId;
            settings.NetworkSettings.Name = draft.NetworkId == Guid.Empty ? null : draft.NetworkName;
        }
        if (draft.WakeToRun != baseline?.WakeToRun) settings.WakeToRun = draft.WakeToRun;

        if (draft.ExecutionTimeLimit != baseline?.ExecutionTimeLimit) settings.ExecutionTimeLimit = draft.ExecutionTimeLimit;
        if (draft.RunIfMissed != baseline?.RunIfMissed) settings.StartWhenAvailable = draft.RunIfMissed;
        if (draft.MultipleInstances != baseline?.MultipleInstances) settings.MultipleInstances = draft.MultipleInstances;
        if (draft.Priority != baseline?.Priority) settings.Priority = draft.Priority;
        if (draft.DeleteWhenExpired != baseline?.DeleteWhenExpired)
            settings.DeleteExpiredTaskAfter = draft.DeleteWhenExpired ? DeleteExpiredAfter : TimeSpan.Zero;
        if (draft.AllowHardTerminate != baseline?.AllowHardTerminate) settings.AllowHardTerminate = draft.AllowHardTerminate;

        if (draft.RestartCount != baseline?.RestartCount || draft.RestartInterval != baseline?.RestartInterval)
        {
            // Task Scheduler only accepts the two together.
            settings.RestartCount = draft.RestartCount;
            settings.RestartInterval = draft.RestartCount > 0 ? draft.RestartInterval : TimeSpan.Zero;
        }

        ApplyTriggers(draft, baseline, definition);
        ApplyActions(draft.Actions, baseline?.Actions ?? Array.Empty<ActionDraft>(), definition.Actions);
    }


    private static void ApplyTriggers(TaskDraft draft, TaskDraft? baseline, TaskDefinition definition)
    {
        var drafts = draft.Triggers;
        var before = baseline?.Triggers ?? Array.Empty<TriggerDraft>();
        var triggers = definition.Triggers;

        // The usual edit leaves the triggers where they are, changes one or two and adds new ones
        // after them: do that in place. For a task with a trigger that the library cannot copy, such
        // as one for a state change inside Windows, there is no other way.
        int existing = triggers.Count;
        bool keepTheirPlaces = drafts.Count >= existing
            && drafts.Take(existing).Select((d, i) => d.SourceIndex == i && SameKind(d, before[i])).All(same => same);
        if (keepTheirPlaces)
        {
            for (int i = 0; i < existing; i++)
                if (drafts[i] != before[i]) Configure(triggers[i], drafts[i], before[i]);
            foreach (var added in drafts.Skip(existing)) Add(triggers, Create(added, draft.Account), added);
            return;
        }

        // Triggers were removed, reordered or changed type: rebuild the list, carrying the
        // originals over as copies so everything about them the editor does not show survives.
        var rebuilt = new List<Trigger>(drafts.Count);
        foreach (var item in drafts)
        {
            if (item.SourceIndex is int source && source < before.Count && SameKind(item, before[source]))
            {
                var copy = (Trigger)triggers[source].Clone();
                if (item != before[source]) Configure(copy, item, before[source]);
                rebuilt.Add(copy);
            }
            else
            {
                var created = Create(item, draft.Account);
                if (item.SourceIndex is int changed && changed < before.Count) KeepWhatEveryTypeHas(triggers[changed], created);
                rebuilt.Add(created);
            }
        }

        triggers.Clear();
        for (int i = 0; i < rebuilt.Count; i++) Add(triggers, rebuilt[i], drafts[i]);
    }

    /// <summary>
    /// Adds a trigger to those of the task. While it belongs to none, the library holds its
    /// repetition in whole minutes, so one with seconds is written once more when it does.
    /// </summary>
    private static void Add(TriggerCollection triggers, Trigger trigger, TriggerDraft draft)
    {
        triggers.Add(trigger);
        if (draft.RepetitionInterval > TimeSpan.Zero
            && (trigger.Repetition.Interval != draft.RepetitionInterval || trigger.Repetition.Duration != draft.RepetitionDuration))
        {
            SetRepetition(trigger, draft);
        }
    }

    /// <summary>True if <paramref name="a"/> can be written onto the trigger object <paramref name="b"/> was read from.</summary>
    private static bool SameKind(TriggerDraft a, TriggerDraft b) =>
        a.Type == b.Type && (a.Type != TriggerType.Monthly || a.MonthlyByWeekday == b.MonthlyByWeekday);

    internal static Trigger Create(TriggerDraft draft, TaskAccount account)
    {
        Trigger trigger = draft.Type switch
        {
            TriggerType.Daily => new DailyTrigger(),
            TriggerType.Weekly => new WeeklyTrigger(),
            TriggerType.Monthly => draft.MonthlyByWeekday ? new MonthlyDOWTrigger() : new MonthlyTrigger(),
            TriggerType.Once => new TimeTrigger(),
            // Without a user these fire for every user's logon or session, which only an
            // administrator may register; a task that runs as one user wants that user anyway.
            TriggerType.AtLogon => new LogonTrigger { UserId = TaskAccounts.TriggerUser(account) },
            TriggerType.SessionStateChange => new SessionStateChangeTrigger { UserId = TaskAccounts.TriggerUser(account) },
            TriggerType.AtStartup => new BootTrigger(),
            TriggerType.OnIdle => new IdleTrigger(),
            TriggerType.Event => new EventTrigger(),
            _ => throw new InvalidOperationException($"A trigger of type {draft.Type} cannot be created here.")
        };
        Configure(trigger, draft, null);
        return trigger;
    }

    /// <summary>For a trigger that became one of another type: takes over what triggers of every type have and the editor does not show.</summary>
    internal static void KeepWhatEveryTypeHas(Trigger from, Trigger to)
    {
        to.Id = from.Id;
        to.ExecutionTimeLimit = from.ExecutionTimeLimit;
        to.Repetition.StopAtDurationEnd = from.Repetition.StopAtDurationEnd && to.Repetition.Interval > TimeSpan.Zero;
    }

    /// <summary>Writes the properties of <paramref name="draft"/> that differ from <paramref name="before"/> (all of them for a new trigger).</summary>
    internal static void Configure(Trigger trigger, TriggerDraft draft, TriggerDraft? before)
    {
        if (draft.Enabled != before?.Enabled) trigger.Enabled = draft.Enabled;
        if (draft.Start != before?.Start || draft.End != before?.End)
        {
            // On a registered trigger the library checks each boundary, as it is set, against the
            // other one as stored at that moment, and it reads a start stored in UTC as UTC. With
            // the end out of the way, both are written from the draft, which holds local time, so
            // a trigger can also be moved past the end it had.
            trigger.EndBoundary = DateTime.MaxValue;
            trigger.StartBoundary = draft.Start ?? DateTime.MinValue;
            trigger.EndBoundary = draft.End ?? DateTime.MaxValue;
        }

        if (draft.RepetitionInterval != before?.RepetitionInterval || draft.RepetitionDuration != before?.RepetitionDuration)
            SetRepetition(trigger, draft);

        bool delayChanged = draft.RandomDelay != before?.RandomDelay;
        switch (trigger)
        {
            case DailyTrigger daily:
                if (draft.DaysInterval != before?.DaysInterval) daily.DaysInterval = draft.DaysInterval;
                if (delayChanged) daily.RandomDelay = draft.RandomDelay;
                break;

            case WeeklyTrigger weekly:
                if (draft.WeeksInterval != before?.WeeksInterval) weekly.WeeksInterval = draft.WeeksInterval;
                if (draft.DaysOfWeek != before?.DaysOfWeek) weekly.DaysOfWeek = draft.DaysOfWeek;
                if (delayChanged) weekly.RandomDelay = draft.RandomDelay;
                break;

            case MonthlyTrigger monthly:
                if (draft.Months != before?.Months) monthly.MonthsOfYear = draft.Months;
                if (draft.DaysOfMonth != before?.DaysOfMonth) monthly.DaysOfMonth = TaskDraftReader.DaysOfMonthFromMask(draft.DaysOfMonth);
                if (draft.LastDayOfMonth != before?.LastDayOfMonth) monthly.RunOnLastDayOfMonth = draft.LastDayOfMonth;
                if (delayChanged) monthly.RandomDelay = draft.RandomDelay;
                break;

            case MonthlyDOWTrigger monthlyByWeekday:
                if (draft.Months != before?.Months) monthlyByWeekday.MonthsOfYear = draft.Months;
                if (draft.DaysOfWeek != before?.DaysOfWeek) monthlyByWeekday.DaysOfWeek = draft.DaysOfWeek;
                if (draft.Weeks != before?.Weeks)
                {
                    // Task Scheduler keeps the last week apart from the others, and the library only ever switches it on.
                    monthlyByWeekday.WeeksOfMonth = draft.Weeks;
                    monthlyByWeekday.RunOnLastWeekOfMonth = draft.Weeks.HasFlag(WhichWeek.LastWeek);
                }
                if (delayChanged) monthlyByWeekday.RandomDelay = draft.RandomDelay;
                break;

            case TimeTrigger once:
                if (delayChanged) once.RandomDelay = draft.RandomDelay;
                break;

            case EventTrigger onEvent:
                if (draft.EventSubscription != before?.EventSubscription) onEvent.Subscription = draft.EventSubscription;
                break;

            case SessionStateChangeTrigger session:
                if (draft.SessionChange != before?.SessionChange) session.StateChange = draft.SessionChange;
                break;
        }
    }

    private static void SetRepetition(Trigger trigger, TriggerDraft draft)
    {
        bool repeats = draft.RepetitionInterval > TimeSpan.Zero;
        trigger.Repetition.Interval = draft.RepetitionInterval;
        trigger.Repetition.Duration = repeats ? draft.RepetitionDuration : TimeSpan.Zero;

        // The editor does not show this one, and a task may only have it together with an interval.
        if (!repeats) trigger.Repetition.StopAtDurationEnd = false;
    }


    private static void ApplyActions(IReadOnlyList<ActionDraft> drafts, IReadOnlyList<ActionDraft> before, ActionCollection actions)
    {
        bool sameList = drafts.Count == actions.Count
            && drafts.Select((d, i) => d.SourceIndex == i).All(same => same);
        if (sameList)
        {
            for (int i = 0; i < drafts.Count; i++)
                if (drafts[i] != before[i] && actions[i] is ExecAction exec) Configure(exec, drafts[i]);
            return;
        }

        var rebuilt = new List<TaskAction>(drafts.Count);
        foreach (var item in drafts)
        {
            if (item.SourceIndex is int source && source < before.Count)
            {
                var copy = (TaskAction)actions[source].Clone();
                if (item != before[source] && copy is ExecAction exec) Configure(exec, item);
                rebuilt.Add(copy);
            }
            else
            {
                var exec = new ExecAction();
                Configure(exec, item);
                rebuilt.Add(exec);
            }
        }

        actions.Clear();
        actions.AddRange(rebuilt);
    }

    private static void Configure(ExecAction action, ActionDraft draft)
    {
        action.Path = draft.Path;
        action.Arguments = draft.Arguments;
        action.WorkingDirectory = draft.WorkingDirectory;
    }
}
