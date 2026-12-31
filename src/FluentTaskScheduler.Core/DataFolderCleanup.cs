namespace FluentTaskScheduler;

/// <summary>
/// Deletes what earlier instances of the app left in the data folder: copies of scripts that were
/// run in the script editor. A copy goes when its run ends, but when the app itself ended first,
/// nothing was there any more to delete it.
/// </summary>
public static class DataFolderCleanup
{
    /// <param name="startedAt">When this instance started, in UTC. A copy that is newer is in use by a run of its own.</param>
    public static void Run(AppPaths paths, DateTime startedAt)
    {
        var folder = new DirectoryInfo(paths.DataFolder);
        if (!folder.Exists) return;

        foreach (FileInfo copy in folder.GetFiles("script-run-*"))
        {
            if (copy.LastWriteTimeUtc < startedAt) Delete(copy.FullName);
        }
    }

    private static void Delete(string copy)
    {
        try
        {
            AppFiles.Delete(copy);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Nothing reads it, and the next start tries again.
            Serilog.Log.Warning(ex, "The copy {Path} of a script that was run could not be removed", copy);
        }
    }
}
