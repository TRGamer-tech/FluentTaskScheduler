using FluentTaskScheduler.Settings;
using FluentTaskScheduler.Tests.Support;
using Microsoft.Extensions.Time.Testing;

namespace FluentTaskScheduler.Tests.Settings;

public sealed class SettingsStoreTests : IDisposable
{
    private readonly TempFolder _folder = new();
    private readonly FakeTimeProvider _time = new();

    public void Dispose() => _folder.Dispose();

    private SettingsStore NewStore() => new(_folder.Paths, _time);

    [Fact]
    public void WithoutAFile_TheDefaultsApply_AndNothingIsWritten()
    {
        using var store = NewStore();

        Assert.Equal(new AppSettings(), store.Current);
        Assert.False(File.Exists(_folder.Paths.SettingsFile));
    }

    [Fact]
    public void AChange_IsVisibleAtOnce_AndOnDiskAfterTheSaveDelay()
    {
        using var store = NewStore();

        store.Update(s => s with { ConfirmDelete = false });

        Assert.False(store.Current.ConfirmDelete);
        Assert.False(File.Exists(_folder.Paths.SettingsFile));

        _time.Advance(TimeSpan.FromSeconds(1));

        using var reopened = NewStore();
        Assert.False(reopened.Current.ConfirmDelete);
    }

    [Fact]
    public void ABurstOfChanges_IsWrittenOnce_WithTheLastValues()
    {
        using var store = NewStore();
        for (int width = 900; width <= 1000; width++)
        {
            store.Update(s => s with { WindowWidth = width });
            _time.Advance(TimeSpan.FromMilliseconds(100)); // shorter than the delay: keeps postponing the write
            Assert.False(File.Exists(_folder.Paths.SettingsFile));
        }

        _time.Advance(TimeSpan.FromSeconds(1));

        using var reopened = NewStore();
        Assert.Equal(1000, reopened.Current.WindowWidth);
    }

    [Fact]
    public void Flush_WritesPendingChangesNow()
    {
        using var store = NewStore();
        store.Update(s => s with { Theme = AppTheme.Dark, SavedTags = ["one", "two"] });

        store.Flush();

        using var reopened = NewStore();
        Assert.Equal(AppTheme.Dark, reopened.Current.Theme);
        Assert.Equal(["one", "two"], reopened.Current.SavedTags);
    }

    [Fact]
    public void Disposing_SavesWhatIsPending()
    {
        var store = NewStore();
        store.Update(s => s with { MinimizeToTray = true });

        store.Dispose();

        using var reopened = NewStore();
        Assert.True(reopened.Current.MinimizeToTray);
    }

    [Fact]
    public void Changed_ReportsTheSettingsBeforeAndAfter_AndOnlyForRealChanges()
    {
        using var store = NewStore();
        var events = new List<SettingsChangedEventArgs>();
        store.Changed += (_, e) => events.Add(e);

        store.Update(s => s with { ReminderLeadMinutes = 15 });
        store.Update(s => s with { ReminderLeadMinutes = 15 });
        store.Update(s => s);

        var change = Assert.Single(events);
        Assert.Equal(5, change.Previous.ReminderLeadMinutes);
        Assert.Equal(15, change.Current.ReminderLeadMinutes);
    }

    [Fact]
    public void AFileWrittenByVersion19_IsReadIncludingItsStringTheme()
    {
        // As 1.9 wrote it: compact, the theme as a name, and state the store no longer owns.
        File.WriteAllText(_folder.Paths.SettingsFile,
            """{"Theme":"Dark","IsOledMode":true,"IsMicaEnabled":false,"Language":"de-DE","ConfirmDelete":false,"RunOnStartup":true,"WindowWidth":1400,"WindowHeight":900,"LastFolderPath":"\\Backups","SavedCategories":["Work"],"SavedTags":[],"IsSnoozed":true,"SnoozeUntilUtc":"2026-01-01T10:00:00Z","SnoozeDisabledTaskPaths":["\\A"],"EnableTaskPipelines":false}""");

        using var store = NewStore();

        Assert.Equal(AppTheme.Dark, store.Current.Theme);
        Assert.True(store.Current.IsOledMode);
        Assert.False(store.Current.IsMicaEnabled);
        Assert.Equal("de-DE", store.Current.Language);
        Assert.False(store.Current.ConfirmDelete);
        Assert.Equal(1400, store.Current.WindowWidth);
        Assert.Equal(@"\Backups", store.Current.LastFolderPath);
        Assert.Equal(["Work"], store.Current.SavedCategories);
        Assert.Empty(store.Current.SavedTags);
        Assert.False(store.Current.EnableTaskPipelines);
        Assert.True(store.Current.ShowNotifications); // not in the file: default
    }

    /// <summary>The file is read setting by setting: one that is forgotten there would be lost with every start.</summary>
    [Fact]
    public void EverySetting_ComesBackFromTheFile()
    {
        var changed = new AppSettings();
        foreach (System.Reflection.PropertyInfo setting in typeof(AppSettings).GetProperties())
        {
            object? other = setting.GetValue(changed) switch
            {
                bool value => !value,
                int value => value + 1,
                string => @"\Something",
                ValueList<string> => (ValueList<string>)["one", "two"],
                Enum value => Enum.GetValues(value.GetType()).GetValue(1),
                var value => throw new InvalidOperationException($"This test has no other value for {setting.Name}, which is {value}.")
            };
            setting.SetValue(changed, other);
        }
        using (var store = NewStore()) store.Update(_ => changed);

        using var reopened = NewStore();

        Assert.Equal(changed, reopened.Current);
        foreach (System.Reflection.PropertyInfo setting in typeof(AppSettings).GetProperties())
            Assert.NotEqual(setting.GetValue(new AppSettings()), setting.GetValue(reopened.Current));
    }

    [Theory]
    [InlineData("")]
    [InlineData("{ \"Theme\": \"Dar")]
    [InlineData("[1, 2, 3]")]
    [InlineData("{ \"Theme\": \"Purple\" }")]
    [InlineData("{ \"WindowWidth\": \"wide\" }")]
    [InlineData("{ \"\\ud800\": 1, \"Theme\": \"Dark\" }")] // a name with half a character in it
    [InlineData("\0\0\0\0\0\0\0\0")] // what a power cut can leave
    public void AnUnreadableFile_IsSetAside_AndTheDefaultsApply(string content)
    {
        File.WriteAllText(_folder.Paths.SettingsFile, content);
        using var log = new CapturedLog();

        using var store = NewStore();

        Assert.Equal(new AppSettings(), store.Current);
        Assert.NotNull(store.UnreadableFileBackup);
        Assert.Equal(content, File.ReadAllText(store.UnreadableFileBackup));
        Assert.False(File.Exists(_folder.Paths.SettingsFile));
        Assert.Contains(store.UnreadableFileBackup, Assert.Single(log.ErrorsAbout(_folder.Paths.SettingsFile))); // so that somebody finds the file again
    }

    /// <summary>A virus scanner, a backup or a sync program can have the file open when the app starts.</summary>
    [Fact]
    public void AFileInUseAtTheStart_IsReadOnceItIsFree_AndNeverWrittenOver()
    {
        using (var earlier = NewStore()) earlier.Update(s => s with { Theme = AppTheme.Dark, SavedTags = ["one", "two"] });
        string stored = File.ReadAllText(_folder.Paths.SettingsFile);
        using var log = new CapturedLog();

        SettingsStore store;
        var changes = new List<SettingsChangedEventArgs>();
        using (InUse(_folder.Paths.SettingsFile))
        {
            store = NewStore();
            Assert.Equal(new AppSettings(), store.Current);

            store.Update(s => s with { HasCompletedOnboarding = true }); // the app takes the user for a new one
            store.Changed += (_, change) => changes.Add(change);
            _time.Advance(TimeSpan.FromMinutes(1));
        }
        Assert.Equal(stored, File.ReadAllText(_folder.Paths.SettingsFile));
        Assert.Single(log.ErrorsAbout(_folder.Paths.SettingsFile)); // one, however often it is tried

        _time.Advance(TimeSpan.FromSeconds(10));
        Assert.Equal(new AppSettings { Theme = AppTheme.Dark, SavedTags = ["one", "two"] }, store.Current);
        Assert.Equal(store.Current, Assert.Single(changes).Current); // so that everything that shows settings follows

        // From here on it is a file like any other.
        store.Update(s => s with { ConfirmDelete = false });
        store.Dispose();
        using var reopened = NewStore();
        Assert.Equal(new AppSettings { Theme = AppTheme.Dark, SavedTags = ["one", "two"], ConfirmDelete = false }, reopened.Current);
    }

    [Fact]
    public void AFileStillInUseWhenTheAppExits_StaysAsItIs_AndTheLogSaysWhatIsLost()
    {
        using (var earlier = NewStore()) earlier.Update(s => s with { Theme = AppTheme.Dark });
        string stored = File.ReadAllText(_folder.Paths.SettingsFile);
        using var log = new CapturedLog();

        using (InUse(_folder.Paths.SettingsFile))
        {
            using var store = NewStore();
            store.Update(s => s with { Theme = AppTheme.Light });
        }

        Assert.Equal(stored, File.ReadAllText(_folder.Paths.SettingsFile));
        string[] errors = log.ErrorsAbout(_folder.Paths.SettingsFile);
        Assert.Equal(2, errors.Length);
        Assert.Contains("lost", errors[1]);
    }

    /// <summary>The data folder can be on a drive that Windows connects a moment after the sign-in.</summary>
    [Fact]
    public void AFileThatOnlyComesAfterTheStart_IsTakenOver_InsteadOfWrittenOver()
    {
        using var store = NewStore();
        File.WriteAllText(_folder.Paths.SettingsFile, """{"Theme":"Dark"}""");

        store.Update(s => s with { HasCompletedOnboarding = true });
        _time.Advance(TimeSpan.FromSeconds(1));

        Assert.Equal(AppTheme.Dark, store.Current.Theme);
        Assert.Equal("""{"Theme":"Dark"}""", File.ReadAllText(_folder.Paths.SettingsFile));
    }

    [Fact]
    public void ImportedSettings_AreNotReplacedByStoredOnesThatOnlyCameAfterTheStart()
    {
        string file = _folder.File("exported.json");
        File.WriteAllText(file, """{"Theme":"Light"}""");
        using var store = NewStore();
        File.WriteAllText(_folder.Paths.SettingsFile, """{"Theme":"Dark","SavedTags":["one"]}""");

        store.Import(file);

        using var reopened = NewStore();
        Assert.Equal(new AppSettings { Theme = AppTheme.Light, SavedTags = ["one"] }, reopened.Current);
    }

    [Fact]
    public void ADamagedFileInUseAtTheStart_IsSetAsideOnceItIsFree_AndWhatWasChangedIsSaved()
    {
        File.WriteAllText(_folder.Paths.SettingsFile, "damaged");

        SettingsStore store;
        using (InUse(_folder.Paths.SettingsFile))
        {
            store = NewStore();
            store.Update(s => s with { Theme = AppTheme.Light });
            _time.Advance(TimeSpan.FromMinutes(1));
        }
        _time.Advance(TimeSpan.FromSeconds(10));

        Assert.Equal("damaged", File.ReadAllText(store.UnreadableFileBackup!));
        Assert.Equal(AppTheme.Light, store.Current.Theme);
        using var reopened = NewStore();
        Assert.Equal(AppTheme.Light, reopened.Current.Theme);
        store.Dispose();
    }

    [Fact]
    public void ASaveThatFails_IsTriedAgain_WithoutAnotherChange()
    {
        using var log = new CapturedLog();
        using var store = NewStore();
        File.WriteAllText(_folder.Paths.SettingsFile + ".tmp", "");
        using (InUse(_folder.Paths.SettingsFile + ".tmp"))
        {
            store.Update(s => s with { Theme = AppTheme.Dark });
            _time.Advance(TimeSpan.FromMinutes(1));
            Assert.False(File.Exists(_folder.Paths.SettingsFile));
        }
        _time.Advance(TimeSpan.FromSeconds(10));

        using var reopened = NewStore();
        Assert.Equal(AppTheme.Dark, reopened.Current.Theme);
        Assert.Single(log.ErrorsAbout(_folder.Paths.SettingsFile));
    }

    // As another program that lets nobody else at the file.
    private static FileStream InUse(string file) => new(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None);

    [Fact]
    public void ValuesOutOfRange_AreBroughtBackIntoRange()
    {
        using var store = NewStore();

        store.Update(s => s with
        {
            ReminderLeadMinutes = 100_000,
            WindowWidth = 0,
            WindowHeight = -5,
            LastFolderPath = " ",
            SavedCategories = ["Work", " work ", "", "Home"]
        });

        Assert.Equal(AppSettings.MaxReminderLeadMinutes, store.Current.ReminderLeadMinutes);
        Assert.Equal(AppSettings.DefaultWindowWidth, store.Current.WindowWidth);
        Assert.Equal(AppSettings.DefaultWindowHeight, store.Current.WindowHeight);
        Assert.Equal("\\", store.Current.LastFolderPath);
        Assert.Equal(["Work", "Home"], store.Current.SavedCategories);
    }

    [Theory]
    [InlineData(@"\Backups", @"\Backups")]
    [InlineData("\\", "\\")]
    [InlineData("", "")]
    [InlineData("Backups", "\\")]
    [InlineData(null, "\\")]
    public void TheLastFolder_IsAFolderPath_OrEmptyForTheRootFolder_AndAnythingElseMeansAllTasks(string? stored, string expected)
    {
        using var store = NewStore();

        store.Update(s => s with { LastFolderPath = stored! });

        Assert.Equal(expected, store.Current.LastFolderPath);
    }

    [Fact]
    public void ExportThenImport_CarriesThePreferencesOver_ButNotTheWindowOfTheOtherMachine()
    {
        string exported = _folder.File("exported.json");
        using (var source = NewStore())
        {
            source.Update(s => s with { Theme = AppTheme.Light, ConfirmDelete = false, WindowWidth = 2000, LastFolderPath = @"\Elsewhere" });
            source.Export(exported);
        }
        File.Delete(_folder.Paths.SettingsFile);

        using var target = NewStore();
        target.Update(s => s with { WindowWidth = 1024 });
        target.Import(exported);

        Assert.Equal(AppTheme.Light, target.Current.Theme);
        Assert.False(target.Current.ConfirmDelete);
        Assert.Equal(1024, target.Current.WindowWidth);
        Assert.Equal("\\", target.Current.LastFolderPath);

        using var reopened = NewStore();
        Assert.Equal(AppTheme.Light, reopened.Current.Theme);
    }

    /// <summary>A file of an older version, or of the sibling app, knows nothing of some settings. That is no reason to lose them.</summary>
    [Fact]
    public void WhatAnImportedFileDoesNotMention_StaysAsItIs()
    {
        string file = _folder.File("other.json");
        File.WriteAllText(file, """{"Theme":"Dark","EnableLogging":false,"OfAnotherApp":["something"]}""");
        using var store = NewStore();
        store.Update(s => s with { ConfirmDelete = false, SavedTags = ["one", "two"], IsMicaEnabled = false });

        store.Import(file);

        Assert.Equal(new AppSettings { Theme = AppTheme.Dark, EnableLogging = false, ConfirmDelete = false, SavedTags = ["one", "two"], IsMicaEnabled = false }, store.Current);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("{ \"name\": \"something else entirely\" }")]
    [InlineData("[]")]
    [InlineData("not json")]
    [InlineData("{ \"ConfirmDelete\": \"maybe\" }")]
    [InlineData("{ \"\\ud800\": 1, \"ConfirmDelete\": true }")] // a name with half a character in it
    public void ImportingAFileThatIsNotSettings_IsRefused_AndChangesNothing(string content)
    {
        string file = _folder.File("other.json");
        File.WriteAllText(file, content);
        using var store = NewStore();
        store.Update(s => s with { ConfirmDelete = false });
        bool raised = false;
        store.Changed += (_, _) => raised = true;

        Assert.Throws<InvalidDataException>(() => store.Import(file));

        Assert.False(store.Current.ConfirmDelete);
        Assert.False(raised);
    }
}
