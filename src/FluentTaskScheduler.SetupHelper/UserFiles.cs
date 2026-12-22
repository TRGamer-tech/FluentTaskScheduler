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

    /// <summary>
    /// Moves the files back to where they were. One that is there again by now stays as it is, and
    /// one that cannot be brought back stays in the safe place for the next time.
    /// </summary>
    /// <exception cref="IOException">Not every file is back. All the others are.</exception>
    public static void PutBack(string safePlace, string folder)
    {
        if (!Directory.Exists(safePlace)) return;

        var failures = new List<Exception>();
        Move(new DirectoryInfo(safePlace), folder, failures);
        if (failures.Count > 0) throw new IOException($"Not every file could be brought back from {safePlace}.", failures[0].HResult);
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

    private static void Move(DirectoryInfo from, string to, List<Exception> failures)
    {
        Directory.CreateDirectory(to);
        foreach (FileSystemInfo entry in from.GetFileSystemInfos())
        {
            string target = Path.Combine(to, entry.Name);
            try
            {
                if (entry is DirectoryInfo folder) Move(folder, target, failures);
                else if (!File.Exists(target)) MoveFile(entry.FullName, target);
                else Discard(entry);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                failures.Add(ex);
            }
        }

        try
        {
            from.Delete();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // What could not come back is still in there, or another program has the folder open. The
            // next Setup finds it again, and an empty folder is in nobody's way.
        }
    }

    private static void MoveFile(string source, string target)
    {
        try
        {
            PastOtherUse(() => File.Move(source, target));
        }
        catch (IOException)
        {
            // A program that reads a file can keep it from being moved, but not from being copied.
            // Under another name first, because whatever has the real name counts as brought back.
            string unfinished = $"{target}.{Guid.NewGuid():N}.tmp";
            try
            {
                File.Copy(source, unfinished);
                File.Move(unfinished, target);
            }
            finally
            {
                File.Delete(unfinished);
            }
        }
    }

    private static void Discard(FileSystemInfo file)
    {
        file.Attributes = FileAttributes.Normal;
        file.Delete();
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
