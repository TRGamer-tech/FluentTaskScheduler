using FluentTaskScheduler.Tests.Support;

namespace FluentTaskScheduler.Tests;

public sealed class DataFolderCleanupTests : IDisposable
{
    private static readonly DateTime StartedAt = new(2031, 5, 6, 7, 8, 9, DateTimeKind.Utc);

    private readonly TempFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    private void Write(string name, DateTime at)
    {
        File.WriteAllText(_folder.File(name), "Get-Date");
        File.SetLastWriteTimeUtc(_folder.File(name), at);
    }

    private string[] Remaining() => Directory.GetFiles(_folder.Path).Select(file => Path.GetFileName(file)).Order(StringComparer.Ordinal).ToArray();

    [Fact]
    public void CopiesOfScriptsAnEarlierInstanceRan_Go_AndTheRestStays()
    {
        DateTime before = StartedAt.AddSeconds(-1);
        Write("script-run-6a4be0a5cf0c4b6a8e4d1f0a1c2b3d4e.ps1", before);
        Write("script-run-0f8fad5bd9cb469fa16570867728950e.ps1.tmp", before);
        Write("script-run-7c9e6679742540de944be07fc1f90ae7.ps1", StartedAt); // a run of this instance
        Write("settings.json", before);
        Write("snooze.json.tmp", before);

        DataFolderCleanup.Run(_folder.Paths, StartedAt);

        Assert.Equal(["script-run-7c9e6679742540de944be07fc1f90ae7.ps1", "settings.json", "snooze.json.tmp"], Remaining());
    }

    [Fact]
    public void WithoutADataFolder_NothingHappens()
    {
        DataFolderCleanup.Run(new AppPaths(_folder.File("not there yet")), StartedAt);

        Assert.Empty(Directory.GetFileSystemEntries(_folder.Path));
    }

    [SkippableFact]
    public void ACopyThatIsInUse_Stays_AndTheOthersGo()
    {
        Skip.IfNot(OperatingSystem.IsWindows(), "Only Windows refuses to delete a file that is open.");
        Write("script-run-1.ps1", StartedAt.AddDays(-1));
        Write("script-run-2.ps1", StartedAt.AddDays(-1));

        using (File.Open(_folder.File("script-run-1.ps1"), FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            DataFolderCleanup.Run(_folder.Paths, StartedAt);
        }

        Assert.Equal(["script-run-1.ps1"], Remaining());
    }
}
