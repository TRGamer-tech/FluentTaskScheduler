using System.Text.Json;
using System.Text.Json.Serialization;

namespace FluentTaskScheduler.Settings;

/// <summary>
/// Settings in a JSON file. Changes are written after a short pause, so a burst of them (dragging
/// the window border) costs one write, and always by replacing the file as a whole.
/// </summary>
public sealed class SettingsStore : ISettingsStore, IDisposable
{
    private static readonly TimeSpan SaveDelay = TimeSpan.FromMilliseconds(500);

    // Another program, a virus scanner for one, can have the file open, as a rule for moments only.
    private static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(2);

    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly string _path;
    private readonly object _gate = new();

    // Held while the file is read or written. A change only waits for _gate, and so never for the disk.
    private readonly object _file = new();

    private readonly ITimer _saveTimer;
    private volatile AppSettings _current;
    private bool _dirty;

    /// <summary>
    /// False until this store has read the file or written it. As long as that is so, the file may
    /// hold settings that could not be read yet, and nothing is written over them.
    /// </summary>
    private bool _fileIsKnown;

    /// <summary>The file could not be read or written, and the log says so.</summary>
    private bool _fileFails;

    public SettingsStore(AppPaths paths, TimeProvider? time = null)
    {
        _path = paths.SettingsFile;
        _saveTimer = (time ?? TimeProvider.System).CreateTimer(_ => Flush(), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        _current = Load();
    }

    public AppSettings Current => _current;

    public event EventHandler<SettingsChangedEventArgs>? Changed;

    /// <summary>
    /// Where a settings file that could not be read was moved when the store started with
    /// defaults instead; null if that did not happen.
    /// </summary>
    public string? UnreadableFileBackup { get; private set; }

    public void Update(Func<AppSettings, AppSettings> change)
    {
        AppSettings previous, current;
        lock (_gate)
        {
            previous = _current;
            current = change(previous).Normalized();
            if (current == previous) return;
            _current = current;
            _dirty = true;
            _saveTimer.Change(SaveDelay, Timeout.InfiniteTimeSpan);
        }
        Changed?.Invoke(this, new SettingsChangedEventArgs(previous, current));
    }

    public void Flush()
    {
        SettingsChangedEventArgs? change = null;
        lock (_file)
        {
            try
            {
                if (!_fileIsKnown && ReadFile() is { } stored) change = TakeOver(stored);
                else Save();
                _fileFails = false;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                TryAgainLater(ex, "Settings could not be saved to {Path}");
            }
        }
        if (change is not null) Changed?.Invoke(this, change);
    }

    private void Save()
    {
        AppSettings current;
        lock (_gate)
        {
            if (!_dirty) return;
            current = _current;
            _dirty = false;
        }

        try
        {
            AppFiles.Write(_path, JsonSerializer.SerializeToUtf8Bytes(current, Json));
            _fileIsKnown = true;
        }
        catch
        {
            lock (_gate) _dirty = true;
            throw;
        }
    }

    /// <summary>Settings that could only be read after the start replace the defaults, and what was changed since.</summary>
    private SettingsChangedEventArgs TakeOver(AppSettings stored)
    {
        Serilog.Log.Warning("The settings in {Path} could only be read now. They apply from here on; what was changed since the start is not kept", _path);
        lock (_gate)
        {
            var change = new SettingsChangedEventArgs(_current, stored);
            _current = stored;
            _dirty = false;
            return change;
        }
    }

    // Tried again until it works. One entry in the log has to do until then.
    private void TryAgainLater(Exception ex, string problem)
    {
        if (!_fileFails) Serilog.Log.Error(ex, problem, _path);
        _fileFails = true;
        _saveTimer.Change(RetryDelay, Timeout.InfiniteTimeSpan);
    }

    public void Export(string path) => File.WriteAllText(path, JsonSerializer.Serialize(_current, Json));

    public void Import(string path)
    {
        string json = File.ReadAllText(path);

        // Settings that have not been read yet come first. Later they would take the place of the imported ones.
        Flush();
        Update(current => (Parse(json, others: current) ?? throw new InvalidDataException("The file does not contain settings of this app.")) with
        {
            WindowWidth = current.WindowWidth,
            WindowHeight = current.WindowHeight,
            LastFolderPath = current.LastFolderPath
        });
        Flush();
    }

    public void Dispose()
    {
        _saveTimer.Dispose();
        Flush();
        if (_dirty) Serilog.Log.Error("The last changes to the settings could not be saved to {Path} and are lost", _path);
    }

    private AppSettings Load()
    {
        for (int attempt = 1; ; attempt++)
        {
            try
            {
                return ReadFile() ?? new AppSettings();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                if (attempt == 5)
                {
                    TryAgainLater(ex, "Settings could not be read from {Path}; the defaults apply until they can");
                    return new AppSettings();
                }
                // Worth a short wait: how the first window looks depends on the settings.
                Thread.Sleep(100);
            }
        }
    }

    /// <summary>What is in the file; null if there is none, or none that makes sense. That one is set aside.</summary>
    private AppSettings? ReadFile()
    {
        if (!File.Exists(_path)) return null;

        AppSettings? settings = Parse(AppFiles.ReadText(_path), others: new AppSettings());
        if (settings is null)
        {
            // Keep what was there: the next save would otherwise overwrite the only copy.
            string backup = Path.ChangeExtension(_path, ".unreadable.json");
            File.Move(_path, backup, overwrite: true);
            UnreadableFileBackup = backup;
            Serilog.Log.Error("The settings in {Path} are damaged; the file was set aside as {Backup}", _path, backup);
        }
        _fileIsKnown = true;
        return settings;
    }

    /// <summary>Null when the text is not a settings file: no JSON object, wrong value types, or none of the known settings in it.</summary>
    /// <param name="others">Gives the settings that the text does not mention.</param>
    private static AppSettings? Parse(string json, AppSettings others)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind != JsonValueKind.Object) return null;

            return SettingsReader.Read(document.RootElement, others)?.Normalized();
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
