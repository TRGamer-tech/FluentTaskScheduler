using FlaUI.Core.AutomationElements;
using FlaUI.Core.Definitions;
using FlaUI.Core.Input;
using FlaUI.Core.Tools;

namespace FluentTaskScheduler.UITests;

/// <summary>The app's life in the notification area of the taskbar.</summary>
public class TrayTests
{
    /// <summary>
    /// Windows ships with its task history switched off, and without it nothing reports what other
    /// programs do to tasks. The window can have been away for days when it comes back.
    /// </summary>
    [Fact]
    public void ClosingTheWindow_OnlyHidesIt_AndStartingTheAppAgainBringsItBack_WithTheTasksThereAreNow()
    {
        using var tasks = new WindowsTasks();
        using var app = AppSession.Launch("tray-close");
        Assert.True(AppSession.Eventually(() => AppSession.Walk(app.Require("TaskList")).Any(element => element.Is(ControlType.ListItem)), seconds: 30), "The list stayed empty.");

        app.Window.Close();

        Assert.True(AppSession.Eventually(() => !app.IsWindowVisible), "Closing did not hide the window.");
        Assert.False(app.HasExited, "The app ended although it has its icon in the notification area.");
        Assert.True(AppSession.Eventually(() => app.SavedSetting("HasSeenTrayHint") == "True"), "The user was not told where the window went.");
        tasks.CreateDaily("Made meanwhile");

        app.StartAgain();

        Assert.True(AppSession.Eventually(() => app.IsWindowVisible), "Starting the app again did not bring the window back.");
        app.SearchTask("Made meanwhile");
    }

    /// <summary>
    /// The display was unplugged meanwhile, or a remote session has a smaller one. Windows moves the
    /// windows that show then, and leaves a hidden one where it was. There is no display to unplug
    /// here, so the test moves the hidden window to where none is.
    /// </summary>
    [Fact]
    public void AWindowHiddenOnADisplayThatIsGone_ComesBackOnTheScreen()
    {
        using var app = AppSession.Launch("tray-display-gone");
        app.Window.Close();
        Assert.True(AppSession.Eventually(() => !app.IsWindowVisible), "Closing did not hide the window.");
        app.MoveOffTheScreen();

        app.StartAgain();

        Assert.True(AppSession.Eventually(() => app.IsWindowVisible), "Starting the app again did not bring the window back.");
        Assert.True(AppSession.Eventually(() => app.Screen.Contains(app.Window.BoundingRectangle)),
            $"The window came back at {app.Window.BoundingRectangle}, which reaches beyond the screen {app.Screen}.");
    }

    [Fact]
    public void TheApp_SavesPower_OnlyWhileItsWindowIsHidden()
    {
        using var app = AppSession.Launch("tray-power");
        Assert.False(app.SavesPower, "The app saves power although its window is showing.");

        app.Window.Close();
        Assert.True(AppSession.Eventually(() => !app.IsWindowVisible), "Closing did not hide the window.");
        Assert.True(AppSession.Eventually(() => app.SavesPower), "The app does not save power while its window is hidden.");

        app.StartAgain();
        Assert.True(AppSession.Eventually(() => app.IsWindowVisible), "Starting the app again did not bring the window back.");
        Assert.True(AppSession.Eventually(() => !app.SavesPower), "The app still saves power although its window is back.");
    }

    [Fact]
    public void WithoutTheIcon_ClosingTheWindowEndsTheApp()
    {
        using var app = AppSession.Launch("tray-off", AppSession.FirstRunDone(("EnableTrayIcon", false)));

        app.Window.Close();

        Assert.True(AppSession.Eventually(() => app.HasExited), "The app kept running with neither a window nor an icon.");
    }

    /// <summary>A silent upgrade, such as winget's, comes while the app is in the notification area.</summary>
    [Fact]
    public void AnInstallerThatIsToReplaceTheApp_CanCloseItWhileItsWindowIsHidden()
    {
        using var app = AppSession.Launch("tray-installer");
        app.Window.Close();
        Assert.True(AppSession.Eventually(() => !app.IsWindowVisible), "Closing did not hide the window.");

        RestartManager.CloseProgramsThatUse(AppSession.ExePath);

        Assert.True(AppSession.Eventually(() => app.HasExited), "The app kept running, and its files stayed in use.");
    }

    /// <summary>
    /// The icon counts the running tasks as soon as it is there, on another thread. Now and then
    /// it had the number ready when the UI thread was gone already, and that crashed the app.
    /// </summary>
    [Fact]
    public void AskedToEndDuringItsStart_TheAppEndsWithoutACrash()
    {
        int[] exitCodes = [.. Enumerable.Range(0, 5).Select(_ => AppSession.EndDuringItsStart())];

        Assert.Equal([0, 0, 0, 0, 0], exitCodes);
    }

    /// <summary>
    /// The app is asked to end as its uninstaller does it. An update and a restart as administrator
    /// end it the same way.
    /// </summary>
    [Fact]
    public void AskedToEnd_TheAppEnds_HoweverManyWindowsItHas()
    {
        using var app = AppSession.Launch("tray-windows", AppSession.FirstRunDone(("ShowNotifications", false), ("HasSeenTrayHint", true)));
        app.Window.Close();
        Assert.True(AppSession.Eventually(() => !app.IsWindowVisible), "Closing did not hide the window.");
        for (int windows = 2; windows <= 3; windows++)
        {
            OpenAnotherWindowAndHideIt(app);
            Assert.Equal(windows, app.OpenWindows.Count);
        }

        Assert.True(AppSession.RequestEnd(), "The app cannot be asked to end.");
        bool ended = AppSession.Eventually(() => app.HasExited);

        // The app takes such a request only once. Ended from outside, it would leave its icon behind, in the way of the next test.
        if (!ended) ChooseFromIconsMenu(app, "Exit");
        Assert.True(ended, "The app kept running, with a window left over.");
    }

    /// <summary>The app takes a window apart that is closed for good, and must leave the others as they are.</summary>
    [Fact]
    public void AWindowClosedFromTheIconsMenu_IsGone_AndTheOtherOneGoesOn()
    {
        using var app = AppSession.Launch("tray-close-window", AppSession.FirstRunDone(("ShowNotifications", false), ("HasSeenTrayHint", true)));
        app.Window.Close();
        Assert.True(AppSession.Eventually(() => !app.IsWindowVisible), "Closing did not hide the window.");
        OpenAnotherWindowAndHideIt(app);
        Thread.Sleep(1000); // see there

        ChooseFromIconsMenu(app, "Close FluentTaskScheduler - Window 2");

        Assert.True(AppSession.Eventually(() => app.OpenWindows.Count == 1), "The window is still there.");
        app.StartAgain();
        Assert.True(AppSession.Eventually(() => app.IsWindowVisible), "The window that was not closed did not come back.");
        app.Require("TaskList");
    }

    [Fact]
    public void MinimizingHidesTheWindowToo_WhenThatIsSwitchedOn()
    {
        using var app = AppSession.Launch("tray-minimize", AppSession.FirstRunDone(("MinimizeToTray", true)));

        app.Window.Patterns.Window.Pattern.SetWindowVisualState(WindowVisualState.Minimized);

        Assert.True(AppSession.Eventually(() => !app.IsWindowVisible), "Minimizing did not hide the window.");
        app.StartAgain();
        Assert.True(AppSession.Eventually(() => app.IsWindowVisible), "Starting the app again did not bring the window back.");
        Assert.True(AppSession.Eventually(() => app.Window.Patterns.Window.Pattern.WindowVisualState.Value == WindowVisualState.Normal), "The window came back minimized.");
        Assert.True(AppSession.Eventually(() => !app.SavesPower), "The app still saves power although its window is back.");

        app.Window.Patterns.Window.Pattern.SetWindowVisualState(WindowVisualState.Minimized);
        Assert.True(AppSession.Eventually(() => !app.IsWindowVisible), "Once the window had come back, minimizing did not hide it any more.");
    }

    /// <summary>
    /// The app has given its hint about the notification area before, and notifications are off:
    /// Windows 10 shows one right above the notification area, over the icon and its menu.
    /// </summary>
    [Fact]
    public void TheIconsMenu_EndsTheApp()
    {
        using var app = AppSession.Launch("tray-exit", AppSession.FirstRunDone(("ShowNotifications", false), ("HasSeenTrayHint", true)));
        app.Window.Close();
        Assert.True(AppSession.Eventually(() => !app.IsWindowVisible), "Closing did not hide the window.");

        ChooseFromIconsMenu(app, "Exit");

        Assert.True(AppSession.Eventually(() => app.HasExited), "Exit in the icon's menu did not end the app.");
    }

    /// <summary>
    /// The snooze keeps the default of not suspending triggers, so it disables none of the
    /// machine's tasks. Notifications are off: one could lie over the icon or its menu. A task
    /// runs meanwhile, so that the pictures of the icon the test leaves show a count as well.
    /// </summary>
    [Fact]
    public void SnoozingAllTasksFromTheIconsMenu_ShowsInItsTooltip_AndResumingThereEndsIt()
    {
        using var tasks = new WindowsTasks();
        tasks.Create("Running", NotificationAreaIcon.RunningTaskXml);
        tasks.Start("Running");
        Assert.True(AppSession.Eventually(() => tasks.IsRunning("Running")), "The task that is to be counted did not start.");
        using var app = AppSession.Launch("tray-snooze", AppSession.FirstRunDone(("ShowNotifications", false), ("HasSeenTrayHint", true)));
        app.Window.Close();
        Assert.True(AppSession.Eventually(() => !app.IsWindowVisible), "Closing did not hide the window.");
        NotificationAreaIcon.SavePicture(app, "running");

        ChooseFromIconsMenu(app, "Snooze All Tasks...", "30 minutes");
        Assert.True(AppSession.Eventually(() => IconName(app).Contains("All tasks snoozed")),
            $"The icon's tooltip does not say that all tasks are snoozed: '{IconName(app)}'");
        NotificationAreaIcon.SavePicture(app, "snoozed");

        ChooseFromIconsMenu(app, "Resume All Tasks");
        Assert.True(AppSession.Eventually(() => IconName(app) is { Length: > 0 } name && !name.Contains("All tasks snoozed")),
            $"The icon's tooltip still says that all tasks are snoozed: '{IconName(app)}'");

        app.StartAgain();
        Assert.True(AppSession.Eventually(() => app.IsWindowVisible), "Starting the app again did not bring the window back.");
        app.Require("SearchBox", 20000);
        Assert.True(app.Find("SnoozeBannerResume", 2000) is null, "The window still says that all tasks are snoozed.");
    }

    /// <summary>
    /// Opens one more window from the icon's menu, while none is showing, and hides it: while a window
    /// shows, its button in the taskbar has the name that the icon is looked for by.
    /// </summary>
    private static void OpenAnotherWindowAndHideIt(AppSession app)
    {
        Thread.Sleep(1000); // the button of the window that was just hidden leaves the taskbar with an animation
        ChooseFromIconsMenu(app, "New Window");
        Assert.True(AppSession.Eventually(() => app.OpenWindows.Exists(TopLevelWindows.IsVisible)), "New Window in the icon's menu opened no window.");
        app.OpenWindows.FindAll(TopLevelWindows.IsVisible).ForEach(TopLevelWindows.Close);
        Assert.True(AppSession.Eventually(() => !app.OpenWindows.Exists(TopLevelWindows.IsVisible)), "Closing the new window did not hide it.");
    }

    /// <summary>Opens the icon's menu and chooses the entry at the end of <paramref name="path"/>, opening the submenus named before it.</summary>
    private static void ChooseFromIconsMenu(AppSession app, params string[] path)
    {
        AutomationElement icon = NotificationAreaIcon.Require(app);
        AutomationElement item = OpenIconsMenuAt(icon, app, path[0]) ?? throw NoEntry(app, path[0]);
        foreach (string name in path.Skip(1))
        {
            item = OpenSubmenu(app, item, name) ?? throw NoEntry(app, name);
        }
        Choose(app, item);
    }

    private static InvalidOperationException NoEntry(AppSession app, string name)
    {
        app.SaveScreen("no-menu-entry");
        return new InvalidOperationException($"The icon's menu has no '{name}' entry.");
    }

    // The icon's menu is one of Windows' own. On Windows 11 its entries do what UI Automation asks
    // of them. On Windows Server 2022, which is built on Windows 10, they answer that the
    // operation is not valid; what the menu shows afterwards tells whether they did it all the same,
    // and where they did not, the mouse does it.

    /// <summary>Opens the submenu of <paramref name="entry"/> and returns the entry of that name in it.</summary>
    private static AutomationElement? OpenSubmenu(AppSession app, AutomationElement entry, string name)
    {
        try
        {
            entry.Patterns.ExpandCollapse.Pattern.Expand();
        }
        catch (InvalidOperationException)
        {
            if (Retry.WhileNull(() => MenuItem(app, name), TimeSpan.FromSeconds(2)).Result is { } opened) return opened;

            // A submenu also opens for a mouse pointer that rests on its entry.
            Mouse.MoveTo(entry.BoundingRectangle.Center());
        }
        return Retry.WhileNull(() => MenuItem(app, name), TimeSpan.FromSeconds(10)).Result;
    }

    /// <summary>Chooses an entry that stands for a command. The menu closes when one is chosen.</summary>
    private static void Choose(AppSession app, AutomationElement entry)
    {
        string name = entry.NameOrEmpty();
        try
        {
            entry.Press();
        }
        catch (InvalidOperationException)
        {
            bool closed = Retry.WhileTrue(() => MenuItem(app, name) is not null, TimeSpan.FromSeconds(1)).Success;
            if (!closed && MenuItem(app, name) is { } stillOffered) Mouse.Click(stillOffered.BoundingRectangle.Center());
        }
    }

    // Now and then the ARM64 build machine loses a right-click on the icon, so it is tried again.
    private static AutomationElement? OpenIconsMenuAt(AutomationElement icon, AppSession app, string name)
    {
        for (int attempt = 0; attempt < 3; attempt++)
        {
            app.StepOverWhatCovers(icon.BoundingRectangle.Center());
            icon.RightClick();
            if (Retry.WhileNull(() => MenuItem(app, name), TimeSpan.FromSeconds(5)).Result is { } item) return item;
        }
        return null;
    }

    /// <summary>What the icon is called, which is its tooltip; empty while it cannot be found.</summary>
    private static string IconName(AppSession app) => NotificationAreaIcon.Find(app) is { } icon ? icon.NameOrEmpty() : "";

    private static AutomationElement? MenuItem(AppSession app, string name) =>
        app.Automation.GetDesktop().FindAllChildren()
            .Where(window => window.Is(ControlType.Menu) || window.ClassNameOrEmpty() == "#32768")
            .SelectMany(AppSession.Walk)
            .FirstOrDefault(element => element.Is(ControlType.MenuItem) && element.NameOrEmpty() == name);
}
