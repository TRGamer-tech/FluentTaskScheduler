using FluentTaskScheduler.Tests.Support;
using FluentTaskScheduler.ViewModels;

namespace FluentTaskScheduler.Tests.Integration;

/// <summary>Opens a real file with the Windows shell. Needs Windows, but no elevation.</summary>
public sealed class ShellLauncherTests
{
    /// <summary>A program holds on to the folder it was started in, and an update cannot replace a folder that is held on to.</summary>
    [SkippableFact]
    public void WhatIsOpened_StartsInTheFolderOfTheUser_NotInThatOfTheApp()
    {
        Skip.IfNot(OperatingSystem.IsWindows(), "the shell only exists on Windows");
        using var folder = new TempFolder();
        string script = folder.File("where.cmd"), answer = folder.File("here.txt");
        File.WriteAllText(script, "@cd > \"%~dp0unfinished.txt\"\r\n@ren \"%~dp0unfinished.txt\" here.txt\r\n");

        Assert.True(new ShellLauncher().TryOpen(script));

        Assert.True(SpinWait.SpinUntil(() => File.Exists(answer), TimeSpan.FromSeconds(30)), "The script did not run.");
        Assert.Equal(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), File.ReadAllText(answer).Trim(), ignoreCase: true);
    }
}
