using System.Globalization;

namespace FluentTaskScheduler.Snoozing;

/// <summary>
/// The end of a snooze as Windows is to carry it out if the app does not: which tasks to enable,
/// and when.
/// </summary>
/// <param name="NotBefore">The moment the snooze ends; null if only the next sign-in ends it.</param>
/// <param name="AtSignIn">
/// The snooze lasts until the user signs out or Windows restarts, so the first sign-in after that
/// is due to end it, but not one before <paramref name="NotBefore"/>.
/// </param>
/// <param name="Tasks">The paths of the tasks.</param>
public sealed record SnoozeAlarm(DateTimeOffset? NotBefore, bool AtSignIn, ValueList<string> Tasks)
{
    /// <summary>Tells the alarms of one moment from those of another. Fit for the name of a task.</summary>
    public string Key => string.Join('-', new[]
    {
        AtSignIn ? "SignIn" : null,
        NotBefore?.UtcDateTime.ToString("yyyyMMdd'T'HHmmssfff'Z'", CultureInfo.InvariantCulture)
    }.Where(part => part is not null));
}

/// <summary>
/// Has Windows end snoozes that the app does not get to end, because it is closed or was
/// uninstalled. The app itself is a little faster while it runs, and then takes the alarm back.
/// </summary>
public interface ISnoozeAlarms
{
    /// <summary>Makes Windows hold exactly the alarms in <paramref name="wanted"/>, and none that this app set before.</summary>
    /// <exception cref="Exception">Windows refused a part of it; the rest is done all the same.</exception>
    void Set(IReadOnlyList<SnoozeAlarm> wanted);
}
