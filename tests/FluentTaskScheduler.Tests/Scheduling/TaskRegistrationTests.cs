using FluentTaskScheduler.Scheduling;
using Microsoft.Win32.TaskScheduler;

namespace FluentTaskScheduler.Tests.Scheduling;

public class TaskRegistrationTests
{
    [Theory]
    [InlineData(TaskLogonType.Password, TaskAccountKind.CurrentUser, true)]
    [InlineData(TaskLogonType.Password, TaskAccountKind.User, true)]
    [InlineData(TaskLogonType.InteractiveTokenOrPassword, TaskAccountKind.User, true)]
    [InlineData(TaskLogonType.S4U, TaskAccountKind.User, true)]
    [InlineData(TaskLogonType.S4U, TaskAccountKind.CurrentUser, false)]
    [InlineData(TaskLogonType.InteractiveToken, TaskAccountKind.User, false)]
    [InlineData(TaskLogonType.ServiceAccount, TaskAccountKind.System, false)]
    [InlineData(TaskLogonType.Group, TaskAccountKind.Group, false)]
    public void WindowsWantsThePasswordAgain_WhereItKeepsIt_AndForAnotherUsersTaskThatRunsWithoutIt(TaskLogonType logonType, TaskAccountKind kind, bool expected) =>
        Assert.Equal(expected, TaskRegistration.NeedsPassword(logonType, new TaskAccount(kind, kind == TaskAccountKind.User ? @"PC\anna" : "")));
}
