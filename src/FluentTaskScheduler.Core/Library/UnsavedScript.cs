using System.Text.Json;

namespace FluentTaskScheduler.Library;

/// <summary>
/// A script that was not saved yet when its editor was closed. It waits in the data folder, in a
/// file of its own, until another editor goes on with it; several windows can each leave one. A
/// file that cannot be written or read goes on record and no further, as neither the end of the
/// app nor its start may fail over it.
/// </summary>
/// <param name="Id">The library's id of the script; null for one that was never saved.</param>
internal sealed record UnsavedScript(string? Id, string Name, string Description, string Text)
{
    // A file in which something is missing is one that cannot be read.
    private static readonly JsonSerializerOptions NothingMissing = new() { RespectNullableAnnotations = true, RespectRequiredConstructorParameters = true };

    public void Leave(AppPaths paths)
    {
        string file = paths.File($"unsaved-script-{Guid.NewGuid():N}.json");
        try
        {
            File.WriteAllText(file, JsonSerializer.Serialize(this));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Serilog.Log.Error(ex, "The script {Name} was not saved, and could not be kept in {Path} either", Name, file);
        }
    }

    /// <summary>The script that was left last, or null if there is none. Its file goes, so that only one editor shows it.</summary>
    public static UnsavedScript? Take(AppPaths paths)
    {
        try
        {
            return new DirectoryInfo(paths.DataFolder).GetFiles("unsaved-script-*.json")
                .OrderByDescending(file => file.LastWriteTimeUtc)
                .Select(TakeFrom)
                .FirstOrDefault(script => script is not null);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Serilog.Log.Warning(ex, "Scripts that were not saved could not be looked for in {Path}", paths.DataFolder);
            return null;
        }
    }

    private static UnsavedScript? TakeFrom(FileInfo file)
    {
        try
        {
            UnsavedScript script = JsonSerializer.Deserialize<UnsavedScript>(File.ReadAllText(file.FullName), NothingMissing)
                                   ?? throw new JsonException("The file holds no script.");
            file.Delete();
            return script;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            // It stays where it is, for the next editor to try or for the user to look into.
            Serilog.Log.Warning(ex, "The script kept in {Path} could not be put into the editor", file.FullName);
            return null;
        }
    }
}
