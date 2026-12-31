using FlaUI.Core.AutomationElements;
using FlaUI.Core.Definitions;
using FlaUI.Core.Tools;

namespace FluentTaskScheduler.UITests;

/// <summary>
/// The dashboard: that it follows what happens to tasks while it is open, and where its entries
/// lead. It learns of what happens from the history Windows records, which the tests that need it
/// switch on for their duration.
/// </summary>
public sealed class DashboardTests : IDisposable
{
    private readonly WindowsTasks _windows = new();

    public void Dispose() => _windows.Dispose();

    [Fact]
    public void TheDashboard_OpensUnderItsHeading_AndCountsATaskCreatedWhileItIsOpen()
    {
        using var history = new HistoryLog();
        using var app = AppSession.Launch("dashboard-counts");

        app.Require("NavDashboard").Press();

        Assert.True(app.Find(e => e.AutomationId == "PageTitle" && e.Name == "Dashboard", 30000) != null, "The dashboard did not open under its heading.");
        int before = TotalTasks(app, 30000);
        app.Snapshot("opened");
        Assert.True(before > 0, "The dashboard counts no tasks.");

        _windows.CreateDaily("Counted");

        bool counted = Retry.WhileFalse(() => TotalTasks(app) > before, TimeSpan.FromSeconds(30), TimeSpan.FromMilliseconds(500), ignoreException: true).Success;
        app.Snapshot("counted");
        Assert.True(counted, $"The dashboard still counts {TotalTasks(app)} tasks after one was added to {before}.");
    }

    [Fact]
    public void ATaskThatRan_IsInTheLog_AndItsEntryLeadsToTheTaskInTheList()
    {
        using var history = new HistoryLog();
        _windows.CreateDaily("Logged");
        using var app = AppSession.Launch("dashboard-log");
        app.Require("NavDashboard").Press();
        app.Require("DashboardLog", 30000);

        _windows.Start("Logged");

        // An entry is named after its task, how the run went and when it ended. The log is a
        // moment behind what happens, and the end of a run is reported once it has settled.
        AutomationElement? entry = app.Find(e => e.ControlType == ControlType.ListItem && e.Name.StartsWith("Logged, Succeeded, ", StringComparison.Ordinal), 60000);
        app.Snapshot("logged");
        Assert.True(entry != null, "The run of the task did not appear in the dashboard's log.");
        ScrollToAndClick(app, entry);

        Assert.True(app.Find(e => e.AutomationId == "PageTitle" && e.Name == "Scheduled Tasks", 20000) != null, "The entry did not lead to the task list.");
        AutomationElement? row = app.Find(e => e.ControlType == ControlType.ListItem && e.Name == "Logged" && e.Parent?.AutomationId == "TaskList", 20000);
        app.Snapshot("task-list");
        Assert.True(row != null && row.Patterns.SelectionItem.Pattern.IsSelected.Value, "The task list does not show the task as selected.");
        Assert.True(AppSession.Eventually(() => row.Properties.HasKeyboardFocus.Value, 5), "The keyboard stayed behind: the keys of the list do nothing for the task it shows.");
    }

    /// <summary>
    /// A task of another folder than the one the list shows is shown among the tasks of all
    /// folders. That is the app's doing and not the user's choice, so the app still opens on the
    /// folder the user chose last.
    /// </summary>
    [Fact]
    public void ATaskOfAnotherFolder_IsShownAmongAllTasks_WithoutThatCountingAsTheUsersChoice()
    {
        const string running = "Runs elsewhere";
        _windows.CreateDaily("Chosen last time");
        using var elsewhere = new WindowsTasks();
        elsewhere.Create(running, NotificationAreaIcon.RunningTaskXml);
        using var app = AppSession.Launch("dashboard-other-folder", AppSession.FirstRunDone(("LastFolderPath", _windows.Folder)));

        // The second time, the list shows all tasks already, and on the way there the app selects
        // the pane's entry for them. Pressing the dashboard's entry again leaves an invocation
        // pending, which the navigation view hands on to that entry as if the user had chosen it.
        for (int time = 1; time <= 2; time++)
        {
            if (!elsewhere.IsRunning(running)) elsewhere.Start(running);
            Assert.True(AppSession.Eventually(() => elsewhere.IsRunning(running)), "The task that the dashboard is to list did not start.");

            app.Require("NavDashboard").Press();
            app.Require("NavDashboard").Press();
            AutomationElement? entry = app.Find(e => e.ControlType == ControlType.ListItem && e.Name == running, 60000);
            app.Snapshot("running");
            Assert.True(entry != null, "The dashboard does not list the running task.");
            ScrollToAndClick(app, entry);

            Assert.True(app.Find(e => e.AutomationId == "PageTitle" && e.Name == "Scheduled Tasks", 20000) != null, "The entry did not lead to the task list.");
            AutomationElement? row = app.Find(e => e.ControlType == ControlType.ListItem && e.Name == running && e.Parent?.AutomationId == "TaskList", 20000);
            app.Snapshot("task-list");
            Assert.True(row != null && row.Patterns.SelectionItem.Pattern.IsSelected.Value, "The task list does not show the task as selected.");
            Assert.True(app.Require("NavAllTasks").Patterns.SelectionItem.Pattern.IsSelected.Value, "The pane does not say that the list shows all tasks.");
        }

        Thread.Sleep(600); // settings are written half a second after a change
        Assert.Equal(_windows.Folder, app.SavedSetting("LastFolderPath"));
    }

    /// <summary>
    /// Clicks an entry of one of the page's lists. The page scrolls and its lists do not, so the
    /// page is scrolled until the whole entry is in view.
    /// </summary>
    private static void ScrollToAndClick(AppSession app, AutomationElement entry)
    {
        AutomationElement page = app.Require("DashboardScroller");
        bool inView = Retry.WhileFalse(() =>
        {
            if (!entry.IsOffscreen && entry.BoundingRectangle.Bottom < page.BoundingRectangle.Bottom) return true;
            page.Patterns.Scroll.Pattern.Scroll(ScrollAmount.NoAmount, ScrollAmount.SmallIncrement);
            return false;
        }, TimeSpan.FromSeconds(30), TimeSpan.FromMilliseconds(100), ignoreException: true).Success;
        app.Snapshot("in-view");
        Assert.True(inView, "The entry could not be scrolled into view.");

        // The window of another program that comes in front right now takes the click. Then the dashboard is still there, and it is clicked again.
        for (int attempt = 0; attempt < 3; attempt++)
        {
            entry.WaitForTheForeground();
            entry.Click();
            if (AppSession.Eventually(() => app.Find("DashboardScroller", 0) == null, seconds: 5)) return;
        }
    }

    private static int TotalTasks(AppSession app, int timeoutMs = 5000) => int.Parse(app.Require("TotalTasksFigure", timeoutMs).Name);
}
