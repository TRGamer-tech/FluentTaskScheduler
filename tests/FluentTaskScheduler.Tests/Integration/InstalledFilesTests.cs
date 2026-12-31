using System.Security.AccessControl;
using System.Security.Principal;
using FluentTaskScheduler.Tests.Support;
using FluentTaskScheduler.Updates;

namespace FluentTaskScheduler.Tests.Integration;

/// <summary>
/// Against real files in the temp folder: one folder stands in for the user's profile, and one for
/// the folder an installation for all users is in. Needs an elevated process, as the update does.
/// </summary>
public sealed class InstalledFilesTests : IDisposable
{
    private const string NeedsRights = "Making administrators the owner of a file needs administrator rights on Windows.";

    private const InheritanceFlags ToEverything = InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit;

    // As the installation's folder passes them on.
    private static readonly string[] InstalledRights =
    [
        "S-1-5-32-544 Allow FullControl, inherited",
        "S-1-5-32-545 Allow ReadAndExecute, Synchronize, inherited"
    ];

    private readonly TempFolder _folder = new();
    private readonly List<string> _failures = [];

    public void Dispose() => _folder.Dispose();

    [SkippableFact]
    public void AfterAnUpdate_TheFilesHaveTheRightsOfTheFolderTheyAreIn()
    {
        Skip.IfNot(SchedulerSandbox.IsElevated, NeedsRights);
        string current = UpdateFromTheProfile();
        Assert.All(ItemsIn(current), item => Assert.NotEqual(InstalledRights, RightsTo(item))); // what is moved keeps its rights

        InstalledFiles.InheritAccess(current, userProfile: _folder.File("Profile"), Log);

        Assert.Empty(_failures);
        Assert.Equal(7, ItemsIn(current).Length);
        Assert.All(ItemsIn(current), item => Assert.Equal(InstalledRights, RightsTo(item)));
        Assert.All(ItemsIn(current), item => Assert.Equal(Administrators, SecurityOf(item).GetOwner(typeof(SecurityIdentifier))));
    }

    [SkippableFact]
    public void WhatALinkLeadsTo_StaysAsItIs()
    {
        Skip.IfNot(SchedulerSandbox.IsElevated, NeedsRights);
        string current = UpdateFromTheProfile();
        string elsewhere = FolderWith("Elsewhere", FileSystemRights.Modify, ToEverything);
        string[] before = RightsTo(elsewhere);
        Directory.CreateSymbolicLink(Path.Combine(current, "Link"), elsewhere);

        InstalledFiles.InheritAccess(current, userProfile: _folder.File("Profile"), Log);

        Assert.Empty(_failures);
        Assert.Equal(before, RightsTo(elsewhere));
    }

    [SkippableFact]
    public void AnInstallationInTheUsersProfile_StaysAsItIs()
    {
        Skip.IfNot(SchedulerSandbox.IsElevated, NeedsRights);
        string current = UpdateFromTheProfile();
        var before = ItemsIn(current).ToDictionary(item => item, RightsTo);

        InstalledFiles.InheritAccess(current, userProfile: _folder.Path.ToUpperInvariant() + @"\", Log);

        Assert.Empty(_failures);
        Assert.All(before, item => Assert.Equal(item.Value, RightsTo(item.Key)));
    }

    /// <summary>An administrator can have given every file rights of its own, and the folder some that only count for itself.</summary>
    [SkippableTheory]
    [InlineData(InheritanceFlags.None)]
    [InlineData(InheritanceFlags.ContainerInherit)] // folders would have rights, but not the files in them
    public void InAFolderThatPassesNothingOnToFiles_TheyKeepTheRightsTheyHave_AsNobodyCouldStartTheAppWithoutAny(InheritanceFlags passedOn)
    {
        Skip.IfNot(SchedulerSandbox.IsElevated, NeedsRights);
        string current = UpdateFromTheProfile(passedOnByTheInstallation: passedOn);
        var before = ItemsIn(current).ToDictionary(item => item, RightsTo);

        InstalledFiles.InheritAccess(current, userProfile: _folder.File("Profile"), Log);

        Assert.Contains(current, Assert.Single(_failures));
        Assert.All(before, item => Assert.Equal(item.Value, RightsTo(item.Key)));
    }

    /// <summary>Unpacks an app in the profile, moves it to the installation as the updater does, and says where it is.</summary>
    private string UpdateFromTheProfile(InheritanceFlags passedOnByTheInstallation = ToEverything)
    {
        string profile = FolderWith("Profile", FileSystemRights.Modify, ToEverything);
        string installation = FolderWith("Installation", FileSystemRights.ReadAndExecute, passedOnByTheInstallation);

        string unpacked = Path.Combine(profile, "tmp_1");
        Directory.CreateDirectory(Path.Combine(unpacked, "Assets", "Icons"));
        foreach (string file in (string[])["App.exe", "Core.dll", @"Assets\Logo.png", @"Assets\Icons\App.ico"])
            File.WriteAllText(Path.Combine(unpacked, file), file);

        // Not everything has to be inherited: entries of its own, no inheritance at all, and the user as the owner.
        Change(Path.Combine(unpacked, "Assets"), security => Allow(security, Users, FileSystemRights.FullControl, ToEverything));
        Change(Path.Combine(unpacked, "Core.dll"), security => security.SetAccessRuleProtection(isProtected: true, preserveInheritance: true));
        using (WindowsIdentity user = WindowsIdentity.GetCurrent()) Change(Path.Combine(unpacked, "App.exe"), security => security.SetOwner(user.User!));

        string current = Path.Combine(installation, "current");
        Directory.Move(unpacked, current);
        return current;
    }

    /// <summary>
    /// A folder that administrators may change and users may use as stated, and that passes this on.
    /// Whoever owns a file in it may change that as well, as in Program Files.
    /// </summary>
    private string FolderWith(string name, FileSystemRights rightsOfUsers, InheritanceFlags passedOn)
    {
        string path = _folder.File(name);
        Directory.CreateDirectory(path);
        Change(path, security =>
        {
            security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
            Allow(security, Administrators, FileSystemRights.FullControl, passedOn);
            Allow(security, Users, rightsOfUsers, passedOn);
            if (passedOn == InheritanceFlags.None) return;
            security.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(WellKnownSidType.CreatorOwnerSid, null), FileSystemRights.FullControl, passedOn, PropagationFlags.InheritOnly, AccessControlType.Allow));
        });
        return path;
    }

    private static SecurityIdentifier Administrators => new(WellKnownSidType.BuiltinAdministratorsSid, null);
    private static SecurityIdentifier Users => new(WellKnownSidType.BuiltinUsersSid, null);

    private static void Allow(FileSystemSecurity security, SecurityIdentifier who, FileSystemRights what, InheritanceFlags inheritance) =>
        security.AddAccessRule(new FileSystemAccessRule(who, what, inheritance, PropagationFlags.None, AccessControlType.Allow));

    private static void Change(string path, Action<FileSystemSecurity> change)
    {
        FileSystemSecurity security = SecurityOf(path);
        change(security);
        if (security is DirectorySecurity folder) new DirectoryInfo(path).SetAccessControl(folder);
        else new FileInfo(path).SetAccessControl((FileSecurity)security);
    }

    private static FileSystemSecurity SecurityOf(string path) =>
        Directory.Exists(path) ? new DirectoryInfo(path).GetAccessControl() : new FileInfo(path).GetAccessControl();

    // The folder itself and everything in it.
    private static string[] ItemsIn(string folder) => [folder, .. Directory.EnumerateFileSystemEntries(folder, "*", SearchOption.AllDirectories)];

    // Who may do what with a file or folder, without what a folder only passes on.
    private static string[] RightsTo(string path) =>
        [.. SecurityOf(path)
            .GetAccessRules(includeExplicit: true, includeInherited: true, typeof(SecurityIdentifier))
            .Cast<FileSystemAccessRule>()
            .Where(rule => !rule.PropagationFlags.HasFlag(PropagationFlags.InheritOnly))
            .Select(rule => $"{rule.IdentityReference} {rule.AccessControlType} {rule.FileSystemRights}, {(rule.IsInherited ? "inherited" : "its own")}")
            .Distinct()
            .Order(StringComparer.Ordinal)];

    private void Log(Exception exception, string message) => _failures.Add($"{message} {exception.Message}");
}
