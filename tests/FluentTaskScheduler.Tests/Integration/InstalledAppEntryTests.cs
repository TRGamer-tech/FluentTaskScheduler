using FluentTaskScheduler.Updates;
using Microsoft.Win32;

namespace FluentTaskScheduler.Tests.Integration;

/// <summary>
/// Against a key of the current user that stands in for the registry of the machine and is removed
/// again. Needs Windows, but no elevation.
/// </summary>
public sealed class InstalledAppEntryTests : IDisposable
{
    private const string NeedsWindows = "the registry only exists on Windows";
    private const string Entry = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\MSI:FluentTaskScheduler";
    private const string InstallFolder = @"C:\Program Files\FluentTaskScheduler";

    private readonly string _name = @"Software\FtsTests_" + Guid.NewGuid().ToString("N")[..8];

    public void Dispose()
    {
        if (OperatingSystem.IsWindows()) Registry.CurrentUser.DeleteSubKeyTree(_name, throwOnMissingSubKey: false);
    }

    private RegistryKey MachineWith(string? installLocation)
    {
        RegistryKey machine = Registry.CurrentUser.CreateSubKey(_name);
        if (installLocation is null) return machine;

        using RegistryKey entry = machine.CreateSubKey(Entry);
        entry.SetValue("DisplayVersion", "1.9.0");
        entry.SetValue("InstallLocation", installLocation);
        return machine;
    }

    private static object? VersionIn(RegistryKey machine)
    {
        using RegistryKey? entry = machine.OpenSubKey(Entry);
        return entry?.GetValue("DisplayVersion");
    }

    // The installer writes the folder with a backslash at the end.
    [SkippableTheory]
    [InlineData(@"C:\Program Files\FluentTaskScheduler\")]
    [InlineData(@"c:\program files\FluentTaskScheduler")]
    public void AfterAnUpdate_TheEntryNamesTheNewVersion(string installLocation)
    {
        Skip.IfNot(OperatingSystem.IsWindows(), NeedsWindows);
        using RegistryKey machine = MachineWith(installLocation);

        InstalledAppEntry.SetVersion(machine, InstallFolder, "2.0.1");

        Assert.Equal("2.0.1", VersionIn(machine));
    }

    [SkippableFact]
    public void TheEntryOfAnotherCopy_StaysAsItIs()
    {
        Skip.IfNot(OperatingSystem.IsWindows(), NeedsWindows);
        using RegistryKey machine = MachineWith(InstallFolder + @"\");

        InstalledAppEntry.SetVersion(machine, @"C:\Users\Alex\AppData\Local\FluentTaskScheduler", "2.0.1");

        Assert.Equal("1.9.0", VersionIn(machine));
    }

    [SkippableFact]
    public void WithoutAnInstallationForAllUsers_NothingIsWritten()
    {
        Skip.IfNot(OperatingSystem.IsWindows(), NeedsWindows);
        using RegistryKey machine = MachineWith(installLocation: null);

        InstalledAppEntry.SetVersion(machine, InstallFolder, "2.0.1");

        Assert.Empty(machine.GetSubKeyNames());
    }
}
