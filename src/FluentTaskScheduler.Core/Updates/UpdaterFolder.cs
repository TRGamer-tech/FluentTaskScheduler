namespace FluentTaskScheduler.Updates;

/// <summary>
/// The folder in the user's profile that Velopack's updater keeps its downloads and a copy of itself
/// in. It does so for an installation for all users, whose own folder it may not write to.
/// </summary>
public static class UpdaterFolder
{
    /// <summary>
    /// Deletes what the updater keeps there. Without the app nobody needs it, and Velopack's
    /// uninstaller leaves it: that looks for it in the profile of Windows itself.
    /// </summary>
    /// <param name="localAppData">The folder of the profile in which Velopack makes one for each app.</param>
    /// <param name="log">Told what could not be deleted.</param>
    public static void Delete(string localAppData, Action<Exception, string> log)
    {
        // Velopack names it after the app's id.
        string folder = Path.Combine(localAppData, "FluentTaskScheduler");

        // An installation for this user alone has the same folder, and an uninstaller of its own.
        if (Directory.Exists(Path.Combine(folder, "current"))) return;

        try
        {
            string packages = Path.Combine(folder, "packages");
            if (Directory.Exists(packages)) Directory.Delete(packages, recursive: true);
            AppFiles.Delete(Path.Combine(folder, "Update.exe"));
            AppFiles.RemoveFolderIfEmpty(folder);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            log(ex, $"What the updater kept in {folder} could not be deleted.");
        }
    }
}
