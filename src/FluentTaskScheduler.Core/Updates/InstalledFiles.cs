using System.Security.AccessControl;
using System.Security.Principal;

namespace FluentTaskScheduler.Updates;

/// <summary>The app's own files in an installation for all users, which only administrators may change.</summary>
public static class InstalledFiles
{
    /// <summary>
    /// Gives the files of an updated copy the access rights that the folder they are in passes on, and
    /// administrators as their owner, which is how the installer leaves them. Velopack's updater unpacks
    /// a new version in the user's profile and moves it into place, and what is moved keeps the access
    /// rights of the user's profile.
    /// </summary>
    /// <param name="appFolder">The folder the update replaced as a whole.</param>
    /// <param name="userProfile">The profile of the user this process runs as. An installation in there is for that user alone and stays as it is.</param>
    /// <param name="log">Told about everything that could not be changed. The rest is changed all the same.</param>
    public static void InheritAccess(string appFolder, string userProfile, Action<Exception, string> log)
    {
        if (appFolder.StartsWith(userProfile.TrimEnd('\\') + @"\", StringComparison.OrdinalIgnoreCase)) return;

        // An update that needed no administrator replaced files that the user may change anyway.
        if (!Environment.IsPrivilegedProcess) return;

        var folder = new DirectoryInfo(appFolder);
        InheritAccess(folder.Parent!, folder, new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null), log);
    }

    private static void InheritAccess(DirectoryInfo from, FileSystemInfo item, SecurityIdentifier administrators, Action<Exception, string> log)
    {
        try
        {
            // The app has no links. Whatever one leads to belongs to somebody else.
            if (item.Attributes.HasFlag(FileAttributes.ReparsePoint)) return;

            // With nothing to inherit there would be no access rights left, and nobody could start the app.
            if (!PassesAccessOn(from)) throw new InvalidOperationException($"{from.FullName} passes no access rights on.");

            // The owner first: some folders, Program Files among them, pass on rights to whoever owns a file.
            Change(item, security => security.SetOwner(administrators));

            // An empty list without protection: Windows puts in what the folder above passes on, and nothing else.
            Change(item, security => security.SetAccessRuleProtection(isProtected: false, preserveInheritance: false));

            // The folder comes before what is in it, so that this inherits what is right by now.
            if (item is not DirectoryInfo folder) return;
            foreach (FileSystemInfo content in folder.EnumerateFileSystemInfos()) InheritAccess(folder, content, administrators, log);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or NotSupportedException)
        {
            log(ex, $"The access rights of {item.FullName} could not be set.");
        }
    }

    // To files and folders alike, and to whatever is in those folders.
    private static bool PassesAccessOn(DirectoryInfo folder) =>
        folder.GetAccessControl(AccessControlSections.Access)
            .GetAccessRules(includeExplicit: true, includeInherited: true, typeof(SecurityIdentifier))
            .Cast<FileSystemAccessRule>()
            .Any(rule => rule.AccessControlType == AccessControlType.Allow
                && rule.InheritanceFlags == (InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit)
                && !rule.PropagationFlags.HasFlag(PropagationFlags.NoPropagateInherit));

    private static void Change(FileSystemInfo item, Action<FileSystemSecurity> change)
    {
        if (item is DirectoryInfo folder)
        {
            var security = new DirectorySecurity();
            change(security);
            folder.SetAccessControl(security);
        }
        else
        {
            var security = new FileSecurity();
            change(security);
            ((FileInfo)item).SetAccessControl(security);
        }
    }
}
