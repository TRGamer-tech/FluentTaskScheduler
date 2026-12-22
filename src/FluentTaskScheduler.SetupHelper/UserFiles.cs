namespace FluentTaskScheduler.SetupHelper;

/// <summary>
/// Carries the user's files over the removal of an older version. Uninstalling, which is also how
/// a newer Setup replaces a version, deletes %LOCALAPPDATA%\FluentTaskScheduler with everything in
/// it. Versions before 2.0 have the settings and scripts there, and a task that was created from
/// one of those scripts runs it from there for good.
/// </summary>
internal static class UserFiles
{
    // What an installation has directly in that folder. Whatever else is in there is the user's.
    private static readonly string[] OfTheInstallation =
        ["current", "packages", "Update.exe", "FluentTaskScheduler.exe", ".msi-installed", "velopack.log"];

    /// <summary>
    /// Copies the user's files to the safe place. The originals stay, so nothing is lost when the
    /// installation is called off before the older version is gone.
    /// </summary>
    public static void Keep(string folder, string safePlace)
    {
        // What an installation that was interrupted left in the safe place may be all there is of it.
        PutBack(safePlace, folder);

        if (!Directory.Exists(folder)) return;

        FileSystemInfo[] files =
        [
            .. new DirectoryInfo(folder).EnumerateFileSystemInfos()
                .Where(entry => !OfTheInstallation.Contains(entry.Name, StringComparer.OrdinalIgnoreCase))
        ];
        if (files.Length > 0) Directory.CreateDirectory(safePlace);
        foreach (FileSystemInfo entry in files) Copy(entry, Path.Combine(safePlace, entry.Name));
    }

    /// <summary>Moves the files back to where they were. One that is there again by now stays as it is.</summary>
    public static void PutBack(string safePlace, string folder)
    {
        if (Directory.Exists(safePlace)) Move(new DirectoryInfo(safePlace), folder);
    }

    private static void Copy(FileSystemInfo source, string target)
    {
        if (source is DirectoryInfo folder)
        {
            Directory.CreateDirectory(target);
            foreach (FileSystemInfo entry in folder.EnumerateFileSystemInfos()) Copy(entry, Path.Combine(target, entry.Name));
        }
        else
        {
            PastOtherUse(() => File.Copy(source.FullName, target, overwrite: true));
        }
    }

    private static void Move(DirectoryInfo from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (FileSystemInfo entry in from.GetFileSystemInfos())
        {
            string target = Path.Combine(to, entry.Name);
            if (entry is DirectoryInfo folder)
            {
                Move(folder, target);
            }
            else if (!File.Exists(target))
            {
                PastOtherUse(() => File.Move(entry.FullName, target));
            }
            else
            {
                entry.Attributes = FileAttributes.Normal;
                entry.Delete();
            }
        }
        from.Delete();
    }

    /// <summary>Another program, such as a virus scanner, can have a file open for a moment.</summary>
    private static void PastOtherUse(Action action)
    {
        for (int attempt = 1; ; attempt++)
        {
            try
            {
                action();
                return;
            }
            catch (IOException) when (attempt < 10)
            {
                Thread.Sleep(300);
            }
        }
    }
}
