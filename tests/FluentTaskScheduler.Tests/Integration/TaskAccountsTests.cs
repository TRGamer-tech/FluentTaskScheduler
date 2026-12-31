using FluentTaskScheduler.Scheduling;
using Microsoft.Win32.TaskScheduler;

namespace FluentTaskScheduler.Tests.Integration;

/// <summary>Accounts are resolved by Windows, so these need Windows but neither a sandbox nor elevation.</summary>
public class TaskAccountsTests
{
    private const string NeedsWindows = "account names are resolved by Windows";

    [SkippableTheory]
    [InlineData("S-1-5-18", TaskAccountKind.System)]
    [InlineData("SYSTEM", TaskAccountKind.System)]
    [InlineData(@"NT AUTHORITY\SYSTEM", TaskAccountKind.System)]
    [InlineData("S-1-5-19", TaskAccountKind.LocalService)]
    [InlineData("LOCAL SERVICE", TaskAccountKind.LocalService)]
    [InlineData("S-1-5-20", TaskAccountKind.NetworkService)]
    [InlineData("NETWORK SERVICE", TaskAccountKind.NetworkService)]
    [InlineData("S-1-5-21-1111111111-2222222222-3333333333-1001", TaskAccountKind.User)]
    [InlineData(@"OTHERPC\nobody", TaskAccountKind.User)]
    public void AUserId_IsClassifiedByWhatItStandsFor(string userId, TaskAccountKind expected)
    {
        Skip.IfNot(OperatingSystem.IsWindows(), NeedsWindows);
        Assert.Equal(expected, TaskAccounts.Classify(userId, TaskLogonType.InteractiveToken).Kind);
    }

    [SkippableFact]
    public void TheCurrentUser_IsRecognisedBySidAndByName()
    {
        Skip.IfNot(OperatingSystem.IsWindows(), NeedsWindows);
        using var identity = System.Security.Principal.WindowsIdentity.GetCurrent();

        Assert.Equal(TaskAccount.CurrentUser, TaskAccounts.Classify(identity.User!.Value, TaskLogonType.InteractiveToken));
        Assert.Equal(TaskAccount.CurrentUser, TaskAccounts.Classify(identity.Name, TaskLogonType.InteractiveToken));
        Assert.Equal(TaskAccount.CurrentUser, TaskAccounts.Classify(Environment.UserName, TaskLogonType.S4U));
    }

    /// <summary>The XML has the account exactly, where the library's principal leaves the domain out.</summary>
    [Theory]
    [InlineData("<UserId>S-1-5-21-1-2-3-500</UserId><LogonType>Password</LogonType>", "S-1-5-21-1-2-3-500")]
    [InlineData(@"<LogonType>S4U</LogonType><UserId>CORP\Administrator</UserId>", @"CORP\Administrator")]
    [InlineData("<GroupId>S-1-5-32-545</GroupId>", "S-1-5-32-545")]
    [InlineData("<UserId></UserId>", null)]
    [InlineData("<RunLevel>LeastPrivilege</RunLevel>", null)]
    public void TheAccountOfATask_IsReadFromItsXml(string principal, string? expected)
    {
        string xml = $"""
            <?xml version="1.0" encoding="UTF-16"?>
            <Task version="1.2" xmlns="http://schemas.microsoft.com/windows/2004/02/mit/task">
              <Triggers><LogonTrigger><UserId>PC\somebody</UserId></LogonTrigger></Triggers>
              <Principals><Principal id="Author">{principal}</Principal></Principals>
              <Actions Context="Author"><Exec><Command>cmd.exe</Command></Exec></Actions>
            </Task>
            """;

        Assert.Equal(expected, TaskAccounts.StoredId(xml));
    }

    [SkippableFact]
    public void AnAccountFromAnotherMachine_KeepsItsNameAndIsReportedMissing()
    {
        Skip.IfNot(OperatingSystem.IsWindows(), NeedsWindows);
        const string foreign = "S-1-5-21-1111111111-2222222222-3333333333-1001";

        Assert.Equal(new TaskAccount(TaskAccountKind.User, foreign), TaskAccounts.Classify(foreign, TaskLogonType.InteractiveToken));
        Assert.False(TaskAccounts.Exists(foreign));
        Assert.True(TaskAccounts.Exists("SYSTEM"));
    }
}
