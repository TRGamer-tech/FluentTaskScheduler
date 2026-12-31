using System.Text.Json;

namespace FluentTaskScheduler.Settings;

/// <summary>
/// Takes the settings out of a settings file, one by one. The serializer could do that in a line, but
/// its code for a type is only made while the app starts: a tenth of a second on a slow computer, before
/// the first window. Code generated for it in advance gives a setting that the file does not have no
/// default, but false or 0.
/// </summary>
internal static class SettingsReader
{
    /// <param name="others">Gives the settings that are not in the file.</param>
    /// <returns>The settings; null when the file has none this app knows.</returns>
    /// <exception cref="JsonException">A setting has a value of another kind.</exception>
    public static AppSettings? Read(JsonElement file, AppSettings others)
    {
        AppSettings settings = others;
        bool any = false;
        foreach (JsonProperty entry in file.EnumerateObject())
        {
            AppSettings? changed;
            try
            {
                changed = With(settings, entry.Name, entry.Value);
            }
            catch (Exception ex) when (ex is InvalidOperationException or FormatException or ArgumentException)
            {
                // The entry as it is written: asked for again, a name with half a character in it would throw again.
                throw new JsonException($"The app has no such setting: {entry}", ex);
            }
            if (changed is null) continue; // of a later version, or somebody's own
            settings = changed;
            any = true;
        }
        return any ? settings : null;
    }

    // The names are the stored format. A test holds this list against the properties there are.
    private static AppSettings? With(AppSettings settings, string name, JsonElement value) => name switch
    {
        nameof(AppSettings.Theme) => settings with { Theme = Member<AppTheme>(value) },
        nameof(AppSettings.IsOledMode) => settings with { IsOledMode = value.GetBoolean() },
        nameof(AppSettings.IsMicaEnabled) => settings with { IsMicaEnabled = value.GetBoolean() },
        nameof(AppSettings.Language) => settings with { Language = value.GetString()! },
        nameof(AppSettings.ConfirmDelete) => settings with { ConfirmDelete = value.GetBoolean() },
        nameof(AppSettings.ShowNotifications) => settings with { ShowNotifications = value.GetBoolean() },
        nameof(AppSettings.EnableTrayIcon) => settings with { EnableTrayIcon = value.GetBoolean() },
        nameof(AppSettings.MinimizeToTray) => settings with { MinimizeToTray = value.GetBoolean() },
        nameof(AppSettings.HasSeenTrayHint) => settings with { HasSeenTrayHint = value.GetBoolean() },
        nameof(AppSettings.EnableLogging) => settings with { EnableLogging = value.GetBoolean() },
        nameof(AppSettings.SeparateLogFiles) => settings with { SeparateLogFiles = value.GetBoolean() },
        nameof(AppSettings.EnableExecutionHistoryLog) => settings with { EnableExecutionHistoryLog = value.GetBoolean() },
        nameof(AppSettings.SmoothScrolling) => settings with { SmoothScrolling = value.GetBoolean() },
        nameof(AppSettings.WindowWidth) => settings with { WindowWidth = value.GetInt32() },
        nameof(AppSettings.WindowHeight) => settings with { WindowHeight = value.GetInt32() },
        nameof(AppSettings.LastFolderPath) => settings with { LastFolderPath = value.GetString()! },
        nameof(AppSettings.LastSeenVersion) => settings with { LastSeenVersion = value.GetString()! },
        nameof(AppSettings.HasCompletedOnboarding) => settings with { HasCompletedOnboarding = value.GetBoolean() },
        nameof(AppSettings.EnableUpcomingReminders) => settings with { EnableUpcomingReminders = value.GetBoolean() },
        nameof(AppSettings.ReminderLeadMinutes) => settings with { ReminderLeadMinutes = value.GetInt32() },
        nameof(AppSettings.ShowHiddenTasks) => settings with { ShowHiddenTasks = value.GetBoolean() },
        nameof(AppSettings.SavedCategories) => settings with { SavedCategories = Texts(value) },
        nameof(AppSettings.SavedTags) => settings with { SavedTags = Texts(value) },
        nameof(AppSettings.SnoozeSuspendsScheduledTasks) => settings with { SnoozeSuspendsScheduledTasks = value.GetBoolean() },
        nameof(AppSettings.SnoozeIncludeMicrosoftTasks) => settings with { SnoozeIncludeMicrosoftTasks = value.GetBoolean() },
        nameof(AppSettings.EnableTaskPipelines) => settings with { EnableTaskPipelines = value.GetBoolean() },
        _ => null
    };

    private static T Member<T>(JsonElement value) where T : struct, Enum =>
        value.ValueKind == JsonValueKind.Number ? (T)Enum.ToObject(typeof(T), value.GetInt32()) : Enum.Parse<T>(value.GetString()!, ignoreCase: true);

    private static ValueList<string> Texts(JsonElement value) =>
        value.ValueKind == JsonValueKind.Null ? [] : value.EnumerateArray().Select(item => item.GetString()!).ToValueList();
}
