using System.Security.Principal;
using System.Xml.Linq;
using Microsoft.Win32.TaskScheduler;

namespace FluentTaskScheduler.Scheduling;

/// <summary>Translates between Task Scheduler principals and the <see cref="TaskAccount"/> the editor shows.</summary>
internal static class TaskAccounts
{
    /// <summary>How long Windows may take to name an account. It asks the account's domain, which can be out of reach.</summary>
    private static readonly TimeSpan LookupTime = TimeSpan.FromSeconds(3);

    /// <summary>The user running this app, as DOMAIN\name.</summary>
    public static string CurrentUserName
    {
        get
        {
            using var identity = WindowsIdentity.GetCurrent();
            return identity.Name;
        }
    }

    /// <summary>The account a task runs as.</summary>
    public static TaskAccount Of(TaskDefinition definition)
    {
        TaskPrincipal principal = definition.Principal;
        string id = IdOf(definition) ?? "";
        return principal.LogonType == TaskLogonType.Group || !string.IsNullOrEmpty(principal.GroupId)
            ? new TaskAccount(TaskAccountKind.Group, DisplayName(id))
            : Classify(id, principal.LogonType);
    }

    /// <summary>The name to register a task under again for <paramref name="account"/>, which <see cref="Of"/> found it to run as.</summary>
    public static string? NameOf(TaskAccount account, TaskPrincipal principal) => account.Kind switch
    {
        TaskAccountKind.CurrentUser => CurrentUserName,
        TaskAccountKind.User or TaskAccountKind.Group when !IsSid(account.Name) => account.Name,
        // Windows has no name for the SID, or not right now: the domain may be out of reach.
        _ => NameInPrincipal(principal)
    };

    /// <summary>
    /// The user or group of a task as its definition stores it: a SID, or in tasks from older versions
    /// of Windows a name with its domain. The principal leaves the domain out, and Windows takes a
    /// name without one for a local account first: "CORP\Administrator" would become "PC\Administrator".
    /// </summary>
    private static string? IdOf(TaskDefinition definition)
    {
        try
        {
            if (StoredId(definition.XmlText) is { } stored) return stored;
        }
        catch (Exception ex)
        {
            Serilog.Log.Warning(ex, "The account of a task could not be read from its XML");
        }
        return NameInPrincipal(definition.Principal);
    }

    /// <summary>The content of the user or group element in the XML of a task; null if it names nobody.</summary>
    internal static string? StoredId(string taskXml) =>
        XElement.Parse(taskXml).Elements().Where(element => element.Name.LocalName == "Principals")
            .Elements().Elements().FirstOrDefault(element => element.Name.LocalName is "UserId" or "GroupId")
            ?.Value.Trim() is { Length: > 0 } id ? id : null;

    private static string? NameInPrincipal(TaskPrincipal principal) =>
        string.IsNullOrEmpty(principal.GroupId) ? principal.UserId : principal.GroupId;

    /// <summary>Works out which account a principal's user ID (a SID or an account name) stands for.</summary>
    internal static TaskAccount Classify(string userId, TaskLogonType logonType)
    {
        if (string.IsNullOrWhiteSpace(userId))
            return logonType == TaskLogonType.ServiceAccount ? TaskAccount.System : TaskAccount.CurrentUser;

        var sid = TryGetSid(userId);
        if (sid is not null)
        {
            if (sid.IsWellKnown(WellKnownSidType.LocalSystemSid)) return TaskAccount.System;
            if (sid.IsWellKnown(WellKnownSidType.LocalServiceSid)) return new TaskAccount(TaskAccountKind.LocalService);
            if (sid.IsWellKnown(WellKnownSidType.NetworkServiceSid)) return new TaskAccount(TaskAccountKind.NetworkService);

            using var current = WindowsIdentity.GetCurrent();
            if (current.User is { } currentSid && sid.Equals(currentSid)) return TaskAccount.CurrentUser;
        }

        return new TaskAccount(TaskAccountKind.User, sid is null ? userId : DisplayName(sid.Value));
    }

    /// <summary>
    /// The user ID and logon type to register a task with for the given account. The service
    /// account names are the spellings the TaskScheduler library accepts; what a task reports
    /// as its own user ID ("LOCAL SERVICE") is not among them.
    /// </summary>
    public static (string? UserId, TaskLogonType LogonType) ToRegistration(TaskAccount account) => account.Kind switch
    {
        TaskAccountKind.System => ("SYSTEM", TaskLogonType.ServiceAccount),
        TaskAccountKind.LocalService => (@"NT AUTHORITY\LOCAL SERVICE", TaskLogonType.ServiceAccount),
        TaskAccountKind.NetworkService => (@"NT AUTHORITY\NETWORK SERVICE", TaskLogonType.ServiceAccount),
        TaskAccountKind.Group => (account.Name, TaskLogonType.Group),
        TaskAccountKind.User => (account.Name, TaskLogonType.InteractiveToken),
        _ => (CurrentUserName, TaskLogonType.InteractiveToken)
    };

    /// <summary>The user a "when this user logs on / locks the session" trigger should watch, or null for any user.</summary>
    public static string? TriggerUser(TaskAccount account) => account.Kind switch
    {
        TaskAccountKind.CurrentUser => CurrentUserName,
        TaskAccountKind.User => account.Name,
        _ => null
    };

    /// <summary>Whether Windows knows the account (a SID or a name) on this computer.</summary>
    public static bool Exists(string account) => TryGetSid(account) is { } sid && IsResolvable(sid);

    private static bool IsResolvable(SecurityIdentifier sid)
    {
        try { sid.Translate(typeof(NTAccount)); return true; }
        catch (Exception ex) when (ex is IdentityNotMappedException or SystemException) { return false; }
    }

    private static bool IsSid(string account) => account.StartsWith("S-1-", StringComparison.OrdinalIgnoreCase);

    private static SecurityIdentifier? TryGetSid(string account)
    {
        try
        {
            return IsSid(account)
                ? new SecurityIdentifier(account)
                : (SecurityIdentifier)new NTAccount(account).Translate(typeof(SecurityIdentifier));
        }
        catch (Exception ex) when (ex is IdentityNotMappedException or ArgumentException or SystemException)
        {
            // Unknown here (another machine's account, a deleted user): treat it as a plain name.
            return null;
        }
    }

    /// <summary>Shows a SID as DOMAIN\name where Windows can resolve it; anything else is returned unchanged.</summary>
    internal static string DisplayName(string account) => IsSid(account) ? Translate(account) ?? account : account;

    /// <summary>The name Windows has for a SID, as DOMAIN\name; null if it has none, or does not come up with it in time.</summary>
    private static string? Translate(string sid)
    {
        var lookup = System.Threading.Tasks.Task.Run(() =>
        {
            try { return new SecurityIdentifier(sid).Translate(typeof(NTAccount)).Value; }
            catch (Exception ex) when (ex is IdentityNotMappedException or ArgumentException or SystemException) { return null; }
        });
        return lookup.Wait(LookupTime) ? lookup.Result : null;
    }
}
