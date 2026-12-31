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

    /// <summary>
    /// Deletes the packages that <paramref name="app"/> was updated with, and those it has passed over.
    /// Velopack keeps the last one to put an update together from it that only has the changes. The
    /// releases of the app have no such updates, so it would take 70 MB of the disk for nothing.
    /// </summary>
    /// <param name="packages">Velopack's folder for them. A package in there that is newer than the app is still to be installed.</param>
    /// <param name="log">Told what could not be deleted. It is tried again at the next start.</param>
    public static void DeleteInstalled(string packages, AppInfo app, Action<Exception, string> log)
    {
        if (!Directory.Exists(packages)) return;

        // FluentTaskScheduler-2.0.1-win-x64-full.nupkg, for example.
        const string prefix = "FluentTaskScheduler-";
        foreach (string package in Directory.EnumerateFiles(packages, prefix + "*-full.nupkg"))
        {
            string version = Path.GetFileName(package)[prefix.Length..].Split('-')[0];
            if (AppInfo.ParseVersion(version) is not { } packed || packed > AppInfo.ParseVersion(app.VersionText)) continue;

            try
            {
                AppFiles.Delete(package);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                log(ex, $"The package {package}, which has been installed, could not be deleted.");
            }
        }
    }
}
