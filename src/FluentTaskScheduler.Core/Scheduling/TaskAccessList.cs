using System.Security.AccessControl;
using Microsoft.Win32.TaskScheduler;
using ScheduledTask = Microsoft.Win32.TaskScheduler.Task;

namespace FluentTaskScheduler.Scheduling;

/// <summary>
/// Who may see, change and start a task: its access list, in the text form Windows has for it (SDDL).
/// A task that is registered anew gets the list that follows from its folder and its account, so
/// what somebody else was allowed has to be carried over.
/// </summary>
internal static class TaskAccessList
{
    public static string Of(ScheduledTask task) => task.GetSecurityDescriptorSddlForm(SecurityInfos.DiscretionaryAcl);

    // Without the flag, Task Scheduler would add an entry for the task's own account.
    public static void Give(ScheduledTask task, string list) => task.SetSecurityDescriptorSddlForm(list, TaskSetSecurityOptions.DontAddPrincipalAce);

    /// <summary>
    /// The access list with which a copy allows and denies all that <paramref name="original"/> does,
    /// next to what follows from its own folder and account; null if <paramref name="copy"/>, the
    /// list it has, is that already.
    /// </summary>
    internal static string? Needed(string original, string copy)
    {
        List<string> before = Entries(original), now = Entries(copy);

        // With nothing from the folder in it, the list was set as a whole and says exactly who may do what.
        bool wasSetAsAWhole = original.Split('(')[0].Contains('P') || !before.Any(IsInherited);
        if (wasSetAsAWhole) return before.ToHashSet().SetEquals(now) ? null : original;

        // What came from the old folder, or from who created the task, is lost if it does not come
        // with the new registration too. It becomes the task's own then.
        List<string> needed =
        [
            .. before.Where(entry => !IsInherited(entry)),
            .. before.Where(IsInherited).Except(now).Select(AsOwn),
            .. now
        ];
        return needed.ToHashSet().SetEquals(now) ? null : "D:AI" + string.Concat(needed.Distinct());
    }

    /// <summary>The entries of an access list, e.g. "(A;ID;FA;;;BA)". The condition some have is in parentheses too.</summary>
    internal static List<string> Entries(string list)
    {
        var entries = new List<string>();
        for (int i = 0, start = 0, depth = 0; i < list.Length; i++)
        {
            if (list[i] == '(' && depth++ == 0) start = i;
            else if (list[i] == ')' && --depth == 0) entries.Add(list[start..(i + 1)]);
        }
        return entries;
    }

    // An entry is "(type;flags;rights;object;inherited object;account)", and ID among the flags says that it was inherited.
    private static bool IsInherited(string entry) => entry.Split(';')[1].Contains("ID", StringComparison.Ordinal);

    private static string AsOwn(string entry)
    {
        string[] fields = entry.Split(';');
        fields[1] = fields[1].Replace("ID", "", StringComparison.Ordinal);
        return string.Join(';', fields);
    }
}
