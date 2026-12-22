using System.Diagnostics;
using FluentTaskScheduler.SetupHelper;
using FluentTaskScheduler.Tests.Support;

namespace FluentTaskScheduler.Tests;

/// <summary>What the Setup does with the user's files while it replaces an older version.</summary>
public sealed class SetupUserFilesTests : IDisposable
{
    private readonly TempFolder _temp = new();

    public void Dispose() => _temp.Dispose();

    // The folder an uninstall deletes, and the one next to it that the files spend that time in.
    private string Folder => _temp.File("FluentTaskScheduler");
    private string SafePlace => Path.Combine(_temp.Path, "TRGamer-tech", "KeptBySetup");

    private static void Write(string folder, string name, string content)
    {
        string file = Path.Combine(folder, name.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, content);
    }

    /// <summary>Every file below a folder with what it holds, e.g. "Scripts/tidy.ps1: mine".</summary>
    private static string[] Content(string folder) =>
        Directory.Exists(folder)
            ? Directory.GetFiles(folder, "*", SearchOption.AllDirectories)
                .Select(file => $"{Path.GetRelativePath(folder, file).Replace(Path.DirectorySeparatorChar, '/')}: {File.ReadAllText(file)}")
                .Order(StringComparer.Ordinal)
                .ToArray()
            : [];

    private void Uninstall() => Directory.Delete(Folder, recursive: true);

    [Fact]
    public void TheUsersFiles_SurviveAnUninstallThatDeletesTheFolder()
    {
        Write(Folder, "settings.json", "mine");
        Write(Folder, "Scripts/tidy.ps1", "mine");
        Write(Folder, "ExecutionHistory/2026/runs.jsonl", "mine");

        UserFiles.Keep(Folder, SafePlace);
        Uninstall();
        UserFiles.PutBack(SafePlace, Folder);

        Assert.Equal(["ExecutionHistory/2026/runs.jsonl: mine", "Scripts/tidy.ps1: mine", "settings.json: mine"], Content(Folder));
        Assert.False(Directory.Exists(SafePlace));
    }

    [Fact]
    public void WhatTheInstallationHasInThatFolder_IsNotCarriedOver()
    {
        foreach (string file in (string[])["current/FluentTaskScheduler.exe", "packages/a.nupkg", "Update.exe", "FluentTaskScheduler.exe", ".msi-installed", "velopack.log", UserFiles.UnfinishedCopy])
        {
            Write(Folder, file, "old version");
        }
        Write(Folder, "settings.json", "mine");

        UserFiles.Keep(Folder, SafePlace);

        Assert.Equal(["settings.json: mine"], Content(SafePlace));
    }

    [Fact]
    public void WithNothingOfTheUsers_NoFolderIsMade()
    {
        UserFiles.Keep(Folder, SafePlace);
        Write(Folder, "Update.exe", "old version");
        UserFiles.Keep(Folder, SafePlace);
        Uninstall();
        UserFiles.PutBack(SafePlace, Folder);

        Assert.False(Directory.Exists(SafePlace));
        Assert.False(Directory.Exists(Folder));
    }

    [Fact]
    public void AnInstallationThatIsCalledOff_LeavesTheFilesWhereTheyWere()
    {
        Write(Folder, "settings.json", "mine");

        UserFiles.Keep(Folder, SafePlace);

        Assert.Equal(["settings.json: mine"], Content(Folder));
    }

    [Fact]
    public void WhatAnInterruptedInstallationLeftInTheSafePlace_ComesBackWithTheNextOne_AndTakesNothingsPlace()
    {
        Write(SafePlace, "Scripts/tidy.ps1", "kept by the interrupted one");
        Write(SafePlace, "settings.json", "kept by the interrupted one");
        Write(Folder, "settings.json", "changed since");

        UserFiles.Keep(Folder, SafePlace);
        Uninstall();
        UserFiles.PutBack(SafePlace, Folder);

        Assert.Equal(["Scripts/tidy.ps1: kept by the interrupted one", "settings.json: changed since"], Content(Folder));
        Assert.False(Directory.Exists(SafePlace));
    }

    [SkippableFact]
    public void AFileThatAnotherProgramReads_ComesBackAllTheSame()
    {
        Skip.IfNot(OperatingSystem.IsWindows(), "only Windows keeps an open file from being moved");
        Write(SafePlace, "Scripts/tidy.ps1", "mine");
        Write(SafePlace, "settings.json", "mine");

        using (new FileStream(Path.Combine(SafePlace, "Scripts", "tidy.ps1"), FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            UserFiles.PutBack(SafePlace, Folder);
        }

        Assert.Equal(["Scripts/tidy.ps1: mine", "settings.json: mine"], Content(Folder));

        // The copy that could not be moved goes away with the next installation.
        UserFiles.PutBack(SafePlace, Folder);
        Assert.False(Directory.Exists(SafePlace));
    }

    [SkippableFact]
    public void ACopyThatAKilledSetupLeftUnfinished_IsNotInTheWayOfTheNextOne()
    {
        Skip.IfNot(OperatingSystem.IsWindows(), "only Windows keeps an open file from being moved");
        Write(SafePlace, "Scripts/tidy.ps1", "mine");
        Write(Folder, UserFiles.UnfinishedCopy, "mi");
        File.SetAttributes(Path.Combine(Folder, UserFiles.UnfinishedCopy), FileAttributes.ReadOnly);

        using (new FileStream(Path.Combine(SafePlace, "Scripts", "tidy.ps1"), FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            UserFiles.PutBack(SafePlace, Folder);
        }

        Assert.Equal(["Scripts/tidy.ps1: mine"], Content(Folder));
    }

    [Fact]
    public void AFileThatCannotComeBack_IsReported_StaysInTheSafePlace_AndDoesNotHoldUpTheOthers()
    {
        Write(SafePlace, "Scripts/tidy.ps1", "mine");
        Write(SafePlace, "Scripts/zip.ps1", "mine");
        Write(SafePlace, "settings.json", "mine");
        string inTheWay = Path.Combine(Folder, "Scripts", "tidy.ps1");
        Directory.CreateDirectory(inTheWay);

        Assert.Throws<IOException>(() => UserFiles.PutBack(SafePlace, Folder));

        Assert.Equal(["Scripts/zip.ps1: mine", "settings.json: mine"], Content(Folder));
        Assert.Equal(["Scripts/tidy.ps1: mine"], Content(SafePlace));

        Directory.Delete(inTheWay);
        UserFiles.PutBack(SafePlace, Folder);
        Assert.Equal(["Scripts/tidy.ps1: mine", "Scripts/zip.ps1: mine", "settings.json: mine"], Content(Folder));
        Assert.False(Directory.Exists(SafePlace));
    }

    [SkippableFact]
    public void AnEmptiedFolderThatAnotherProgramIsIn_DoesNotStopTheSetup()
    {
        Skip.IfNot(OperatingSystem.IsWindows(), "only Windows keeps a folder that a program is in from being deleted");
        Write(SafePlace, "settings.json", "mine");

        using var program = Process.Start(new ProcessStartInfo("ping.exe", "-n 60 127.0.0.1")
        {
            WorkingDirectory = SafePlace,
            RedirectStandardOutput = true
        })!;
        try
        {
            program.StandardOutput.ReadLine();   // It is up and running, and in that folder.
            UserFiles.PutBack(SafePlace, Folder);
            Assert.True(Directory.Exists(SafePlace));
        }
        finally
        {
            program.Kill();
            program.WaitForExit();
        }

        Assert.Equal(["settings.json: mine"], Content(Folder));
        UserFiles.PutBack(SafePlace, Folder);
        Assert.False(Directory.Exists(SafePlace));
    }

    [Fact]
    public void AReadOnlyFile_IsCarriedOverToo_AndDoesNotStandInTheWayOfTheNextTime()
    {
        Write(Folder, "Scripts/tidy.ps1", "mine");
        File.SetAttributes(Path.Combine(Folder, "Scripts", "tidy.ps1"), FileAttributes.ReadOnly);

        UserFiles.Keep(Folder, SafePlace);
        UserFiles.Keep(Folder, SafePlace);
        File.SetAttributes(Path.Combine(Folder, "Scripts", "tidy.ps1"), FileAttributes.Normal);
        Uninstall();
        UserFiles.PutBack(SafePlace, Folder);

        Assert.Equal(["Scripts/tidy.ps1: mine"], Content(Folder));
        File.SetAttributes(Path.Combine(Folder, "Scripts", "tidy.ps1"), FileAttributes.Normal);
    }
}
