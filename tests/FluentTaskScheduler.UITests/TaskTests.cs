using System.Drawing;
using System.Text.Json.Nodes;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Definitions;
using FlaUI.Core.Input;
using FlaUI.Core.WindowsAPI;

namespace FluentTaskScheduler.UITests;

/// <summary>The task list and the task editor, checked against what Task Scheduler itself reports afterwards.</summary>
public sealed class TaskTests : IDisposable
{
    private readonly WindowsTasks _windows = new();

    public void Dispose() => _windows.Dispose();

    [Fact]
    public void ATaskCreatedOutsideTheApp_IsListed_AndTheMenuKeyOpensItsMenu()
    {
        _windows.CreateDaily("Made elsewhere");
        using var app = AppSession.Launch("listed");

        app.Require("SearchBox").TypeText("Made elsewhere");
        app.Snapshot("searched");

        Assert.True(app.Find(RowNamed("Made elsewhere"), 20000) != null, "The task created with schtasks is not in the list.");

        // Every row has the same check box and switch; a screen reader tells them apart by the task's name.
        Assert.True(app.FindByName("Select Made elsewhere") != null, "The row's check box does not say which task it selects.");
        Assert.True(app.FindByName("Enable Made elsewhere") != null, "The row's switch does not say which task it enables.");

        FocusRow(app, "Made elsewhere");
        Keyboard.TypeSimultaneously(VirtualKeyShort.SHIFT, VirtualKeyShort.F10);
        AutomationElement? delete = app.Find("RowDeleteItem", 10000);
        app.Snapshot("menu");
        Assert.True(delete != null, "Shift+F10 did not open the menu of the row.");
        delete.Press();
        app.Require("PrimaryButton");
        Assert.Contains("Are you sure you want to delete 'Made elsewhere'?", app.OpenDialogText());
        app.Require("PrimaryButton").AsButton().Invoke();
        Assert.True(AppSession.Eventually(() => !_windows.Exists("Made elsewhere")), "The task was not deleted. " + app.OpenDialogText());
    }

    /// <summary>
    /// Sorted by status, a task that is switched off goes down past others. The rows it passes stay
    /// selected, and so does its own.
    /// </summary>
    [Fact]
    public void SortedByStatus_WhatIsSelected_StaysSelected_WhenATaskChangesPlace()
    {
        foreach (string task in new[] { "Sorted A", "Sorted B", "Sorted C", "Sorted D" }) _windows.CreateDaily(task);
        using var app = AppSession.Launch("sorted", AppSession.FirstRunDone(("LastFolderPath", _windows.Folder)));
        Assert.True(AppSession.Eventually(() => RowsIn(app) == 4), "The list does not show the four tasks of the folder.");
        app.ToolbarButton("SortButton").Press();
        app.Require("SortByStatusItem").Press();
        string first = Rows().First().Name, third = Rows().ElementAt(2).Name;
        foreach (string task in new[] { first, third })
            (app.FindByName("Select " + task, ControlType.CheckBox) ?? throw new InvalidOperationException($"The row of '{task}' has no check box.")).AsCheckBox().Toggle();
        Assert.Equal("2 selected", app.Require("SelectionCount").Name);

        (app.FindByName("Enable " + first) ?? throw new InvalidOperationException($"The row of '{first}' has no switch.")).Patterns.Toggle.Pattern.Toggle();

        Assert.True(AppSession.Eventually(() => Rows().Last().Name == first), $"The list shows {string.Join(", ", Rows().Select(row => row.Name))}, although '{first}' was switched off.");
        app.Snapshot("switched-off");
        Assert.Equal([third, first], Rows().Where(row => row.Patterns.SelectionItem.Pattern.IsSelected.Value).Select(row => row.Name));

        IEnumerable<AutomationElement> Rows() =>
            AppSession.Walk(app.Require("TaskList")).Where(element => element.Is(ControlType.ListItem)).OrderBy(row => row.BoundingRectangle.Top);
    }

    [Fact]
    public void ANewWeeklyTask_IsSavedWithTheChosenDaysAndTime()
    {
        string name = "FtsUiTests_Weekly_" + Guid.NewGuid().ToString("N")[..8];
        using var app = AppSession.Launch("weekly");
        OpenFolderlessList(app);

        app.ToolbarButton("NewTaskButton").Press();
        app.Require("EditorName", 20000).AsTextBox().Text = name;
        app.Snapshot("editor-new");

        app.Require("TriggerTypeBox").AsComboBox().Select(2); // one time, daily, weekly, ...
        Toggle(app, "Wed");
        Toggle(app, "Fri");

        // A new trigger starts on the hour; picking 05 in the minutes makes it five past.
        PickMinutes(app, "05");

        app.Require("EditorProgram").AsTextBox().Text = "cmd.exe";
        app.Require("EditorArguments").AsTextBox().Text = "/c exit 0";

        // Enter saves from every field, and with it what was typed into that field right before.
        app.Require("TriggerWeeksInterval").TypeText("3");
        app.Snapshot("editor-filled");
        app.Window.WaitForTheForeground();
        Keyboard.Type(VirtualKeyShort.ENTER);

        try
        {
            Assert.True(AppSession.Eventually(() => WindowsTasks.Root.Exists(name)), "Enter did not save the task. " + ProblemsShown(app));
            app.Snapshot("saved");

            string trigger = WindowsTasks.Root.Element(name, "Triggers", "CalendarTrigger")?.ToString() ?? "";
            Assert.Contains("ScheduleByWeek", trigger);
            Assert.Contains("Monday", trigger);
            Assert.Contains("Wednesday", trigger);
            Assert.Contains("Friday", trigger);
            Assert.DoesNotContain("Tuesday", trigger);
            Assert.Contains("<WeeksInterval>3</WeeksInterval>", trigger);

            DateTime start = DateTime.Parse(WindowsTasks.Root.Value(name, "Triggers", "CalendarTrigger", "StartBoundary")!);
            Assert.Equal(5, start.Minute);
            Assert.Equal(0, start.Second);
        }
        finally
        {
            WindowsTasks.Root.Delete(name);
        }
    }

    /// <summary>
    /// The tags box suggests the tags kept in the settings. Enter takes the suggestion picked in the
    /// list and, with no list open, saves the task, as Enter does in the editor's other fields.
    /// </summary>
    [Fact]
    public void ATagChosenFromTheSuggestions_CompletesTheOneTyped_AndEnterSavesTheTask()
    {
        string name = "FtsUiTests_Tags_" + Guid.NewGuid().ToString("N")[..8];
        using var app = AppSession.Launch("tags", AppSession.FirstRunDone(("SavedTags", new JsonArray("nightly", "disk"))));
        OpenFolderlessList(app);

        app.ToolbarButton("NewTaskButton").Press();
        app.Require("EditorName", 20000).AsTextBox().Text = name;
        app.Require("EditorProgram").AsTextBox().Text = "cmd.exe";
        var tags = app.Find(element => element.ControlType == ControlType.Edit && element.Parent?.AutomationId == "EditorTags")
                   ?? throw new InvalidOperationException("The tags box has no text box.");
        tags.TypeText("backup, ni");
        Wait(); // the box suggests once the typing pauses
        app.Snapshot("tag-suggested");
        app.Window.WaitForTheForeground();
        Keyboard.Type(VirtualKeyShort.DOWN);
        Keyboard.Type(VirtualKeyShort.ENTER);
        Wait();
        app.Snapshot("tag-chosen");
        app.Window.WaitForTheForeground();
        Keyboard.Type(VirtualKeyShort.ENTER);

        try
        {
            Assert.True(AppSession.Eventually(() => WindowsTasks.Root.Exists(name)), "Enter did not save the task. " + ProblemsShown(app));
            Assert.Contains("\"Tags\":[\"backup\",\"nightly\"]", WindowsTasks.Root.Value(name, "RegistrationInfo", "Description"));
        }
        finally
        {
            WindowsTasks.Root.Delete(name);
        }
    }

    [Fact]
    public void SwitchingOffTheRunTimeLimit_LeavesTheAccountAndEverythingElseAlone()
    {
        _windows.Create("Nightly", SystemTaskXml);
        using var app = AppSession.Launch("limit");

        app.SearchTask("Nightly");
        OpenEditor(app, "Nightly");
        app.Expand("EditorSettings");
        app.Snapshot("editor-settings");
        var limit = app.Require("EditorLimitRunTime").AsCheckBox();
        Assert.True(limit.IsChecked, "The editor does not show the task's run time limit.");
        limit.Toggle();
        Assert.Equal("Normal", app.Require("EditorPriority").AsComboBox().SelectedItem?.Name);
        app.Require("PrimaryButton").AsButton().Invoke();

        Assert.True(AppSession.Eventually(() => _windows.Value("Nightly", "Settings", "ExecutionTimeLimit") == "PT0S"),
            "The run time limit was not switched off. " + ProblemsShown(app));
        Assert.Equal("S-1-5-18", _windows.Value("Nightly", "Principals", "Principal", "UserId"));
        Assert.Equal("HighestAvailable", _windows.Value("Nightly", "Principals", "Principal", "RunLevel"));
        Assert.Equal("4", _windows.Value("Nightly", "Settings", "Priority"));
        Assert.Equal("true", _windows.Value("Nightly", "Settings", "WakeToRun"));
        Assert.Equal("PT45M", _windows.Value("Nightly", "Triggers", "CalendarTrigger", "Repetition", "Interval"));
        Assert.Contains("robocopy", _windows.Value("Nightly", "Actions", "Exec", "Command"));

        // Opened again, the limit stays off instead of coming back.
        OpenEditor(app, "Nightly");
        app.Expand("EditorSettings");
        Assert.False(app.Require("EditorLimitRunTime").AsCheckBox().IsChecked, "The limit is shown as on again.");
        app.Snapshot("editor-reopened");
    }

    /// <summary>
    /// Arguments can go over several lines, as in a task made with PowerShell that has a script in
    /// them. A text box for one line takes the first and hands back no more than that, once a key
    /// is typed into it. Enter begins no further line: it saves the task, as in the other boxes.
    /// </summary>
    [Fact]
    public void ArgumentsOfSeveralLines_AllStay_WhenSomethingIsTypedAfterTheLast_AndEnterSavesThem()
    {
        const string lines = "-NoProfile -Command Write-Output 1\nWrite-Output 2\nWrite-Output 3";
        _windows.Create("Several lines", SystemTaskXml
            .Replace("<Command>robocopy<", "<Command>powershell.exe<", StringComparison.Ordinal)
            .Replace(@"C:\a D:\b /MIR", lines, StringComparison.Ordinal));
        using var app = AppSession.Launch("arguments");
        app.SearchTask("Several lines");
        OpenEditor(app, "Several lines");
        var arguments = app.Require("EditorArguments").AsTextBox();

        // A single key, so that one that did not arrive can be pressed again.
        bool typed = false;
        for (int attempt = 0; attempt < 3 && !typed; attempt++)
        {
            arguments.WaitForTheForeground();
            arguments.Focus();
            Keyboard.TypeSimultaneously(VirtualKeyShort.CONTROL, VirtualKeyShort.END);
            Keyboard.Type(VirtualKeyShort.KEY_0);
            typed = AppSession.Eventually(() => arguments.Text.EndsWith('0'), seconds: 3);
        }
        app.Snapshot("typed");
        Assert.True(typed, $"Typing at the end left the arguments as \"{arguments.Text}\".");
        arguments.WaitForTheForeground();
        Keyboard.Type(VirtualKeyShort.ENTER);

        string? saved = null;
        bool allStayed = AppSession.Eventually(() =>
            (saved = _windows.Value("Several lines", "Actions", "Exec", "Arguments")?.ReplaceLineEndings("\n")) == lines + "0");
        Assert.True(allStayed, $"The task now has the arguments \"{saved}\". " + ProblemsShown(app));
    }

    /// <summary>
    /// What other programs do to tasks shows up without pressing Refresh. The app learns of it
    /// from the history Windows records, which the test switches on for its duration.
    /// </summary>
    [Fact]
    public void ATaskCreatedAndDeletedElsewhereWhileTheListIsOpen_AppearsAndDisappearsByItself()
    {
        using var history = new HistoryLog();
        using var app = AppSession.Launch("live");
        OpenFolderlessList(app);
        Assert.True(app.Find(element => element.ControlType == ControlType.ListItem, 30000) != null, "The list stayed empty.");
        app.Require("SearchBox").TypeText("Arrives later");
        Assert.True(AppSession.Eventually(() => app.Find(RowNamed("Arrives later"), 500) == null), "A task of that name is already there.");

        _windows.CreateDaily("Arrives later");

        bool appeared = app.Find(RowNamed("Arrives later"), 30000) != null;
        app.Snapshot("appeared");
        Assert.True(appeared, "The task created with schtasks did not appear by itself.");

        _windows.Delete("Arrives later");

        Assert.True(AppSession.Eventually(() => app.Find(RowNamed("Arrives later"), 500) == null, seconds: 30), "The deleted task stayed in the list.");
    }

    [Fact]
    public void TheShortcutOverview_ListsTheKeysOfTheTaskList()
    {
        using var app = AppSession.Launch("shortcuts");

        app.ToolbarButton("ShortcutsButton").Press();

        Assert.True(app.Find(element => element.Name == "Ctrl+N", 10000) != null, "The overview did not open or does not list Ctrl+N.");
        Assert.NotNull(app.FindByName("Refresh the task list"));
        app.Snapshot("shortcuts");
    }

    /// <summary>
    /// A key that is held down repeats, and running a task from the list starts it next to an
    /// instance that is running already. Ctrl+R held a moment too long is still one wish to run it.
    /// </summary>
    [Fact]
    public void CtrlRHeldDown_StartsTheSelectedTaskOnce()
    {
        _windows.Create("Runs for a while", NotificationAreaIcon.RunningTaskXml.Replace("<Settings>", "<Settings><MultipleInstancesPolicy>Parallel</MultipleInstancesPolicy>"));
        using var app = AppSession.Launch("run-key-held");
        AutomationElement row = app.SearchTask("Runs for a while");
        row.Select();
        row.Focus();
        app.Window.WaitForTheForeground();

        Keyboard.Press(VirtualKeyShort.CONTROL);
        try
        {
            // What Windows reports of a key held down: that it went down, again and again, and at the end that it came up.
            for (int repeat = 0; repeat < 6; repeat++)
            {
                Keyboard.Press(VirtualKeyShort.KEY_R);
                Thread.Sleep(200);
            }
        }
        finally
        {
            Keyboard.Release(VirtualKeyShort.KEY_R);
            Keyboard.Release(VirtualKeyShort.CONTROL);
        }

        Assert.True(AppSession.Eventually(() => _windows.CountInstances("Runs for a while") > 0), "Ctrl+R did not start the task.");
        Thread.Sleep(2000); // for the starts that must not come
        app.Snapshot("started");
        Assert.Equal(1, _windows.CountInstances("Runs for a while"));
    }

    [Fact]
    public void ATasksDetails_ShowWhatItRuns_AndAfterARunWhatBecameOfIt()
    {
        using var history = new HistoryLog(switchOn: false);
        _windows.CreateDaily("Detailed");
        using var app = AppSession.Launch("details");
        app.SearchTask("Detailed");
        app.OpenDetails("Detailed");
        bool showsAction = app.FindByName("cmd.exe /c exit 0", ControlType.Text, 20000) != null;
        app.Snapshot("details-opened");
        Assert.True(showsAction, "The details do not show the task's action.");

        // Windows ships with task history switched off; the details offer to switch it on.
        if (app.Find("DetailsSwitchLogOnButton", 3000) is { } switchOn)
        {
            switchOn.Press();
            Assert.True(AppSession.Eventually(() => app.Find("DetailsSwitchLogOnButton", 500) is null), "History could not be switched on. " + ProblemsShown(app, "DetailsProblem"));
        }

        app.Require("DetailsRunButton").Press();
        Assert.True(AppSession.Eventually(() => app.Find("DetailsRunButton", 500) is null), "Run did not close the details.");

        // The log is written a moment after the fact.
        app.OpenDetails("Detailed");
        Assert.True(AppSession.Eventually(() =>
        {
            app.Require("DetailsReloadButton").Press();
            Thread.Sleep(1500);
            return app.Require("DetailsLastResult").Name == "Succeeded (0)";
        }, seconds: 40), $"The history does not show the run; last result reads '{app.Require("DetailsLastResult").Name}'. " + ProblemsShown(app, "DetailsProblem"));
        app.Snapshot("details-history");
        Assert.NotNull(app.Find(element => element.ControlType == ControlType.ListItem && element.Parent?.AutomationId == "DetailsHistory", 5000));
    }

    [Fact]
    public void InANarrowWindow_TheDetailsGiveWay_InsteadOfBeingCutOff()
    {
        _windows.CreateDaily("Seen narrow");
        // German has the longest texts.
        using var app = AppSession.Launch("details-narrow", AppSession.FirstRunDone(("Language", "de-DE")));
        app.SearchTask("Seen narrow");
        app.OpenDetails("Seen narrow");

        app.Resize(560, 800);
        app.Snapshot("narrow");

        // The last button of the task's row of buttons, and of the history's.
        Rectangle window = app.Window.BoundingRectangle;
        foreach (string id in new[] { "DetailsDeleteButton", "DetailsCopyButton" })
        {
            var control = app.Require(id);
            Rectangle bounds = control.BoundingRectangle;
            Assert.False(control.IsOffscreen, $"{id} cannot be seen.");
            Assert.True(bounds.Left >= window.Left && bounds.Right <= window.Right, $"{id} at {bounds} is not inside the window at {window}.");
        }
    }

    /// <summary>
    /// The list reuses its rows as it scrolls. A row's switch must never take that for the user
    /// switching a task on or off.
    /// </summary>
    [Fact]
    public void ScrollingThroughTheList_ChangesNoTask()
    {
        var before = WindowsTasks.EnabledStates();
        using var app = AppSession.Launch("scroll");
        OpenFolderlessList(app);
        Assert.True(app.Find(element => element.ControlType == ControlType.ListItem, 30000) != null, "The list stayed empty.");

        var scroll = app.Require("TaskList").Patterns.Scroll.Pattern;
        Assert.True(AppSession.Eventually(() => scroll.VerticallyScrollable.Value), "The list does not scroll, so no row is ever reused.");
        for (int page = 0; page < 300 && scroll.VerticalScrollPercent.Value < 100; page++)
        {
            scroll.Scroll(ScrollAmount.NoAmount, ScrollAmount.LargeIncrement);
            Thread.Sleep(40);
        }
        app.Snapshot("bottom");
        for (int page = 0; page < 300 && scroll.VerticalScrollPercent.Value > 0; page++)
        {
            scroll.Scroll(ScrollAmount.NoAmount, ScrollAmount.LargeDecrement);
            Thread.Sleep(40);
        }
        Wait();

        Assert.Null(app.OpenDialogText());
        var after = WindowsTasks.EnabledStates();
        string[] changed = before.Where(task => after.TryGetValue(task.Key, out bool enabled) && enabled != task.Value).Select(task => task.Key).ToArray();
        Assert.True(changed.Length == 0, "Scrolling switched these tasks on or off: " + string.Join(", ", changed));
    }

    [Fact]
    public void ATaskExportedForAnAccountUnknownHere_IsImportedForTheCurrentUser()
    {
        // The dialog names the task after the file.
        string name = "FtsUiTests_Foreign_" + Guid.NewGuid().ToString("N")[..8];
        string file = Path.Combine(Path.GetTempPath(), name + ".xml");
        File.WriteAllText(file, ForeignTaskXml, System.Text.Encoding.Unicode);
        using var app = AppSession.Launch("import");
        try
        {
            app.ToolbarButton("ImportButton").PressWithKeyboard();
            app.ChooseFile(file);

            app.Require("ImportName", 20000);
            app.Snapshot("import-dialog");
            Assert.Equal(name, app.Require("ImportName").AsTextBox().Text);
            Assert.True(app.Find("ImportAccountMissing", 2000) is { IsOffscreen: false }, "The dialog does not say that the account is unknown here.");
            app.Require("PrimaryButton").AsButton().Invoke();

            Assert.True(AppSession.Eventually(() => WindowsTasks.Root.Exists(name)), "The task was not imported. " + ProblemsShown(app, "ImportProblem"));
            string? user = WindowsTasks.Root.Value(name, "Principals", "Principal", "UserId");
            Assert.NotNull(user);
            Assert.DoesNotContain("1111111111", user);
            Assert.Contains("ping", WindowsTasks.Root.Value(name, "Actions", "Exec", "Command"));
            app.Snapshot("imported");
            Assert.Null(app.OpenDialogText());
        }
        finally
        {
            WindowsTasks.Root.Delete(name);
            File.Delete(file);
        }
    }

    [Fact]
    public void AFolder_CanBeCreatedAndDeletedFromTheTree()
    {
        // The test's own folder, which is removed afterwards if the test does not get to delete it.
        string name = _windows.Folder.TrimStart('\\');
        using var app = AppSession.Launch("folders");

        app.Require("NewFolderButton").Press();
        app.Require("PromptInput").AsTextBox().Text = name;
        app.Require("PrimaryButton").AsButton().Invoke();

        var folder = app.Find(element => element.ControlType == ControlType.TreeItem && element.Name == name, 20000);
        app.Snapshot("folder-created");
        Assert.True(folder != null, "The new folder is not in the tree.");

        folder.RightClick();
        var delete = app.Find(element => element.ControlType == ControlType.MenuItem && element.Name == "Delete", 5000)
                     ?? throw new InvalidOperationException("The folder's menu has no Delete entry.");
        delete.Patterns.Invoke.Pattern.Invoke();
        app.Require("PrimaryButton").AsButton().Invoke();

        Assert.True(AppSession.Eventually(() => app.Find(element => element.ControlType == ControlType.TreeItem && element.Name == name, 500) == null),
            "The folder is still in the tree after deleting it.");
    }

    /// <summary>
    /// Goes through folders with the mouse, as a user does: one, another, the same once more, and
    /// back to the first, directly and by way of all tasks. In 2.0.0 the window froze on the
    /// second click.
    /// </summary>
    [Fact]
    public void FoldersClickedOneAfterAnother_AreShown_AndTheWindowKeepsAnswering()
    {
        using var other = new WindowsTasks();
        _windows.CreateDaily("In the first folder");
        other.CreateDaily("In the second folder");
        using var app = AppSession.Launch("folders-clicked");

        ClickAndExpect(_windows, "In the first folder");
        app.Snapshot("first");
        ClickAndExpect(other, "In the second folder");
        app.Snapshot("second");
        ClickAndExpect(other, "In the second folder");
        ClickAndExpect(_windows, "In the first folder");

        app.Require("NavAllTasks").Press();
        Assert.True(AppSession.Eventually(() => RowsIn(app) > 1), "The list does not show the tasks of all folders.");
        ClickAndExpect(other, "In the second folder");
        app.Snapshot("after-all-tasks");

        void ClickAndExpect(WindowsTasks folder, string task)
        {
            string name = folder.Folder.TrimStart('\\');
            AutomationElement FolderInTree() =>
                app.Find(element => element.ControlType == ControlType.TreeItem && element.Name == name, 20000)
                ?? throw new InvalidOperationException($"'{name}' is not in the tree.");

            FolderInTree().Click();
            Wait();
            app.WaitUntilItAnswers();
            Assert.True(app.Find(RowNamed(task), 20000) != null, $"The list does not show '{task}' after a click on its folder.");
            Assert.True(AppSession.Eventually(() => RowsIn(app) == 1), "The list shows tasks of other folders as well.");
            Assert.True(AppSession.Eventually(() => FolderInTree().Patterns.SelectionItem.Pattern.IsSelected.Value), "The tree does not highlight the folder that was clicked.");
            Assert.True(AppSession.Eventually(() => app.SavedSetting("LastFolderPath") == folder.Folder), "settings.json does not have the folder that was clicked.");
        }
    }

    [Fact]
    public void TheList_OpensOnTheFolderChosenLast_AndRemembersAChoiceOfAllTasks()
    {
        _windows.CreateDaily("Chosen last time");
        using var app = AppSession.Launch("last-folder", AppSession.FirstRunDone(("LastFolderPath", _windows.Folder)));

        Assert.True(app.Find(RowNamed("Chosen last time"), 20000) != null, "The list does not show the task of the folder chosen last.");
        app.Snapshot("opened");
        int rows = RowsIn(app);
        Assert.True(rows == 1, $"The list shows {rows} tasks instead of the one in the folder.");

        app.Require("NavAllTasks").Press();
        Assert.True(AppSession.Eventually(() => app.SavedSetting("LastFolderPath") == @"\"), "settings.json does not say that all tasks were chosen.");
    }

    [Fact]
    public void TheTree_HighlightsTheFolderTheListOpensOn()
    {
        _windows.CreateDaily("Chosen last time");
        using var app = AppSession.Launch("last-folder-tree", AppSession.FirstRunDone(("LastFolderPath", _windows.Folder)));

        string name = _windows.Folder.TrimStart('\\');
        var folder = app.Find(element => element.ControlType == ControlType.TreeItem && element.Name == name, 20000)
                     ?? throw new InvalidOperationException("The folder is not in the tree.");
        bool highlighted = AppSession.Eventually(() => folder.Patterns.SelectionItem.Pattern.IsSelected.Value);
        app.Snapshot("tree");
        Assert.True(highlighted, "The tree does not highlight the folder the list opened on.");
    }

    /// <summary>
    /// Collapsing the parent of the folder the list shows takes the highlight off the folder, but
    /// the tree keeps it for when the folder is in view again. All tasks chosen in the meantime
    /// has to end that, and stay the choice.
    /// </summary>
    [Fact]
    public void AllTasksChosenWhileTheFolderIsCollapsedAway_StaysTheChoice_WhenTheFolderIsInViewAgain()
    {
        _windows.CreateDaily("Chosen last time");
        using var app = AppSession.Launch("last-folder-collapsed", AppSession.FirstRunDone(("LastFolderPath", _windows.Folder)));
        AutomationElement TreeItem(string name) =>
            app.Find(element => element.ControlType == ControlType.TreeItem && element.Name == name, 20000)
            ?? throw new InvalidOperationException($"'{name}' is not in the tree.");
        string folder = _windows.Folder.TrimStart('\\');
        Assert.True(AppSession.Eventually(() => TreeItem(folder).Patterns.SelectionItem.Pattern.IsSelected.Value), "The tree does not highlight the folder the list opened on.");

        AutomationElement library = TreeItem("Task Scheduler Library");
        library.Patterns.ExpandCollapse.Pattern.Collapse();
        Wait();
        app.Require("NavAllTasks").Press();
        Assert.True(AppSession.Eventually(() => app.SavedSetting("LastFolderPath") == @"\"), "settings.json does not say that all tasks were chosen.");
        library.Patterns.ExpandCollapse.Pattern.Expand();
        Wait();
        app.Snapshot("expanded");

        Assert.False(TreeItem(folder).Patterns.SelectionItem.Pattern.IsSelected.Value, "The folder is highlighted again although all tasks were chosen.");
        Wait(); // settings are written half a second after a change
        Assert.Equal(@"\", app.SavedSetting("LastFolderPath"));
        int rows = RowsIn(app);
        Assert.True(rows > 1, $"The list shows {rows} task(s) instead of the tasks of all folders.");
    }

    /// <summary>
    /// New task in the pane is for the folder the list shows, as it is in the toolbar. That goes
    /// for another page as well: the list is still on its folder there, and the tree in the pane
    /// goes on highlighting it.
    /// </summary>
    [Fact]
    public void NewTaskInThePane_GoesIntoTheFolderShown_FromAnyPage_AndTheListStaysOnThatFolder()
    {
        _windows.CreateDaily("Chosen last time");
        using var app = AppSession.Launch("last-folder-new-task", AppSession.FirstRunDone(("LastFolderPath", _windows.Folder)));
        Assert.True(app.Find(RowNamed("Chosen last time"), 20000) != null, "The list does not show the task of the folder chosen last.");

        app.Require("NavAdd").Press();
        SaveANewTaskInTheFolder(app, "Made from the pane");
        AssertTheListIsOnTheFolder(app, tasks: 2);

        app.Require("NavQuickActions").Press();
        Assert.True(app.Find(element => element.AutomationId == "PageTitle" && element.Name == "Quick Actions", 30000) != null, "The quick actions did not open.");
        app.Require("NavAdd").Press();
        SaveANewTaskInTheFolder(app, "Made from another page");
        AssertTheListIsOnTheFolder(app, tasks: 3);

        Wait(); // settings are written half a second after a change
        Assert.Equal(_windows.Folder, app.SavedSetting("LastFolderPath"));
    }

    /// <summary>
    /// A task made from a template is a new task like any other: it goes into the folder the list
    /// shows, and the list then shows it there.
    /// </summary>
    [Fact]
    public void ATaskFromATemplate_GoesIntoTheFolderShown_AndTheListStaysOnThatFolder()
    {
        _windows.CreateDaily("Chosen last time");
        using var app = AppSession.Launch("last-folder-template", AppSession.FirstRunDone(("LastFolderPath", _windows.Folder)));
        Assert.True(app.Find(RowNamed("Chosen last time"), 20000) != null, "The list does not show the task of the folder chosen last.");

        // Pressing the entry that is selected already leaves an invocation pending in the pane,
        // which the navigation view hands on with the next change of the selection. The list of
        // one folder selects no entry, so here it comes with none, and the folder must stay.
        app.Require("NavScriptLibrary").Press();
        app.Require("Template.TempCleanup", 20000);
        app.Require("NavScriptLibrary").Press();
        app.Require("Template.TempCleanup").Press();
        SaveANewTaskInTheFolder(app, "Made from a template");
        AssertTheListIsOnTheFolder(app, tasks: 2);

        Wait(); // settings are written half a second after a change
        Assert.Equal(_windows.Folder, app.SavedSetting("LastFolderPath"));
    }

    private const string ForeignTaskXml = """
        <?xml version="1.0" encoding="UTF-16"?>
        <Task version="1.2" xmlns="http://schemas.microsoft.com/windows/2004/02/mit/task">
          <RegistrationInfo><Author>OTHERPC\someone</Author></RegistrationInfo>
          <Triggers><TimeTrigger><StartBoundary>2031-05-06T07:08:00</StartBoundary><Enabled>true</Enabled></TimeTrigger></Triggers>
          <Principals>
            <Principal id="Author">
              <UserId>S-1-5-21-1111111111-2222222222-3333333333-1001</UserId>
              <LogonType>InteractiveToken</LogonType>
              <RunLevel>LeastPrivilege</RunLevel>
            </Principal>
          </Principals>
          <Settings><Enabled>true</Enabled><ExecutionTimeLimit>PT1H</ExecutionTimeLimit></Settings>
          <Actions Context="Author"><Exec><Command>ping</Command><Arguments>-n 1 127.0.0.1</Arguments></Exec></Actions>
        </Task>
        """;

    private const string SystemTaskXml = """
        <?xml version="1.0" encoding="UTF-16"?>
        <Task version="1.3" xmlns="http://schemas.microsoft.com/windows/2004/02/mit/task">
          <RegistrationInfo><Author>CORP\admin</Author><Description>Copies the day's work</Description></RegistrationInfo>
          <Triggers>
            <CalendarTrigger>
              <Repetition><Interval>PT45M</Interval><Duration>PT6H</Duration><StopAtDurationEnd>false</StopAtDurationEnd></Repetition>
              <StartBoundary>2030-01-02T03:04:05</StartBoundary>
              <Enabled>true</Enabled>
              <ScheduleByDay><DaysInterval>2</DaysInterval></ScheduleByDay>
            </CalendarTrigger>
          </Triggers>
          <Principals><Principal id="Author"><UserId>S-1-5-18</UserId><RunLevel>HighestAvailable</RunLevel></Principal></Principals>
          <Settings>
            <MultipleInstancesPolicy>Queue</MultipleInstancesPolicy>
            <DisallowStartIfOnBatteries>true</DisallowStartIfOnBatteries>
            <StopIfGoingOnBatteries>true</StopIfGoingOnBatteries>
            <AllowHardTerminate>false</AllowHardTerminate>
            <StartWhenAvailable>true</StartWhenAvailable>
            <RunOnlyIfNetworkAvailable>false</RunOnlyIfNetworkAvailable>
            <AllowStartOnDemand>true</AllowStartOnDemand>
            <Enabled>true</Enabled>
            <Hidden>false</Hidden>
            <RunOnlyIfIdle>false</RunOnlyIfIdle>
            <WakeToRun>true</WakeToRun>
            <ExecutionTimeLimit>PT72H</ExecutionTimeLimit>
            <Priority>4</Priority>
          </Settings>
          <Actions Context="Author"><Exec><Command>robocopy</Command><Arguments>C:\a D:\b /MIR</Arguments></Exec></Actions>
        </Task>
        """;

    private static Func<AutomationElement, bool> RowNamed(string name) =>
        element => element.ControlType == ControlType.ListItem && element.Name == name;

    private static void OpenFolderlessList(AppSession app) => app.Require("NavAllTasks").Press();

    /// <summary>Selects the row of a task and gives it the keyboard.</summary>
    private static void FocusRow(AppSession app, string task)
    {
        AutomationElement row = app.Find(RowNamed(task), 10000) ?? throw new InvalidOperationException($"The task '{task}' is not in the list.");
        app.Window.WaitForTheForeground();
        row.Patterns.SelectionItem.Pattern.Select();
        row.Focus();
        Wait();
    }

    private static int RowsIn(AppSession app) => AppSession.Walk(app.Require("TaskList")).Count(element => element.ControlType == ControlType.ListItem);

    /// <summary>
    /// Fills in the editor that has just opened for a new task, with a command that does nothing,
    /// and saves it. The task has to go into the test's folder: had the list been switched to all
    /// tasks on the way to the editor, it would go into the root folder instead.
    /// </summary>
    private void SaveANewTaskInTheFolder(AppSession app, string task)
    {
        // Under a name of its own: a task that went into the root folder after all is removed by that name.
        string name = $"FtsUiTests_{Guid.NewGuid().ToString("N")[..8]} {task}";
        app.Require("EditorName", 20000).AsTextBox().Text = name;
        app.Require("EditorProgram").AsTextBox().Text = "cmd.exe";
        app.Require("EditorArguments").AsTextBox().Text = "/c exit 0";
        app.Snapshot("editor");
        app.Require("PrimaryButton").AsButton().Invoke();
        try
        {
            Assert.True(AppSession.Eventually(() => _windows.Exists(name) || WindowsTasks.Root.Exists(name)), "The task was not created. " + ProblemsShown(app));
            Assert.True(_windows.Exists(name), "The task went into the root folder instead of the folder the list shows.");
        }
        finally
        {
            WindowsTasks.Root.Delete(name);
        }
        Assert.True(AppSession.Eventually(() => app.Find("EditorName", 500) == null), "The editor did not close.");
    }

    /// <summary>The list shows the tasks of the test's folder and no others, and the pane does not say that it shows all tasks.</summary>
    private static void AssertTheListIsOnTheFolder(AppSession app, int tasks)
    {
        int rows = 0;
        bool onTheFolder = AppSession.Eventually(() => (rows = RowsIn(app)) == tasks);
        app.Snapshot("list");
        Assert.True(onTheFolder, $"The list shows {rows} tasks instead of the {tasks} in the folder.");
        Assert.False(app.Require("NavAllTasks").Patterns.SelectionItem.Pattern.IsSelected.Value, "The pane says that the list shows all tasks.");
    }

    /// <summary>A click on a row shows the task's details; the editor is one button further.</summary>
    private static void OpenEditor(AppSession app, string taskName)
    {
        app.OpenDetails(taskName);
        app.Require("DetailsEditButton").Press();
        app.Require("EditorName", 20000);
    }

    private static void Toggle(AppSession app, string name)
    {
        var button = app.Find(element => element.ControlType == ControlType.Button && element.Name == name && element.Patterns.Toggle.IsSupported)
                     ?? throw new InvalidOperationException($"No toggle button '{name}'.");
        button.Patterns.Toggle.Pattern.Toggle();
    }

    /// <summary>
    /// Picks the minutes of a trigger's start in its time picker. The picker closes by itself when
    /// a window of another program takes the foreground, as a console window of the build machine's
    /// own setup does now and then, so a pick the picker closed under is made again.
    /// </summary>
    private static void PickMinutes(AppSession app, string minutes)
    {
        const int attempts = 3;
        for (int attempt = 1; !TryPickMinutes(app, minutes); attempt++)
        {
            if (attempt == attempts) throw new InvalidOperationException($"In {attempts} attempts the time picker never stayed open until the minutes were picked.");
        }
    }

    /// <returns>False if the picker closed before the pick was confirmed.</returns>
    private static bool TryPickMinutes(AppSession app, string minutes)
    {
        app.Window.WaitForTheForeground();
        var timeButton = app.Find(element => element.AutomationId == "FlyoutButton" && element.Parent?.AutomationId == "TriggerStartTime")
                         ?? throw new InvalidOperationException("The time picker has no button.");
        try
        {
            timeButton.Patterns.Invoke.Pattern.Invoke();
            var accept = app.Require("AcceptButton");
            var item = app.Find(element => element.ControlType == ControlType.ListItem && element.Name == minutes
                                           && element.Parent?.AutomationId == "MinuteLoopingSelector")
                       ?? throw new InvalidOperationException($"The minutes do not offer {minutes}.");
            item.Select();
            Wait();
            app.Snapshot("time-picker");
            accept.Patterns.Invoke.Pattern.Invoke();
            Wait();
            return true;
        }
        catch (Exception) when (app.Find("AcceptButton", 0) is null)
        {
            // Whatever step failed, it failed because the picker was no longer there.
            return false;
        }
    }

    private static string ProblemsShown(AppSession app, string infoBar = "EditorProblems") =>
        app.Find(infoBar, 500) is { } bar ? $"The dialog says: {AppSession.TextIn(bar)}" : "";

    private static void Wait() => Thread.Sleep(600);
}
