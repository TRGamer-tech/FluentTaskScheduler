using System.Security;
using Microsoft.Win32;

namespace FluentTaskScheduler.Updates;

/// <summary>
/// The app's entry in Windows' list of installed apps, for an installation for all users. Windows
/// Settings shows the version that stands there, and winget decides by it whether to upgrade.
/// </summary>
public static class InstalledAppEntry
{
    // Velopack's installer names the entry after the app's id.
    private const string Key = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\MSI:FluentTaskScheduler";

    /// <summary>
    /// Notes the version the app was updated to. Velopack's updater does so itself for an
    /// installation for one user. It misses the entry for all users, because it is a 32-bit
    /// program, and Windows shows those another part of the registry than the installer writes to.
    /// </summary>
    /// <param name="machine">Where the entries for all users are: <see cref="Registry.LocalMachine"/>.</param>
    /// <param name="installFolder">Where the updated copy is installed. The entry of another copy stays as it is.</param>
    /// <param name="version">The version the way the installer writes it, e.g. "2.0.1".</param>
    public static void SetVersion(RegistryKey machine, string installFolder, string version)
    {
        try
        {
            using (RegistryKey? entry = machine.OpenSubKey(Key))
            {
                if (entry?.GetValue("InstallLocation") is not string location || !IsSameFolder(location, installFolder)) return;
            }
            using RegistryKey? writable = machine.OpenSubKey(Key, writable: true);
            writable?.SetValue("DisplayVersion", version);
        }
        catch (Exception ex) when (ex is SecurityException or UnauthorizedAccessException or IOException)
        {
            // Only the list is out of date then, and an updater's start has nobody to tell.
        }
    }

    private static bool IsSameFolder(string one, string other) =>
        Path.TrimEndingDirectorySeparator(one).Equals(Path.TrimEndingDirectorySeparator(other), StringComparison.OrdinalIgnoreCase);
}
