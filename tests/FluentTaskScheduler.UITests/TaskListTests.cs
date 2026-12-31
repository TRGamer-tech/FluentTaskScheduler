using FlaUI.Core.AutomationElements;
using FlaUI.Core.Definitions;
using FlaUI.Core.Input;
using FlaUI.Core.WindowsAPI;

namespace FluentTaskScheduler.UITests;

/// <summary>
/// What a click or a key does in the task list and in the folder tree next to it, as long as it
/// changes nothing about the tasks themselves. These tests use the app that is running for the
/// accessibility tests anyway: starting one for each would take longer than the tests do.
/// </summary>
[Collection(AccessibilityApp.Collection)]
public sealed class TaskListTests(AccessibilityApp shared) : IDisposable
{
    public void Dispose() => shared.CloseDialogs();

    /// <summary>
    /// The category in a task's row leads to the other tasks of that category. A click on the rest
    /// of the row opens the task's details, and the one must not do the other as well.
    /// </summary>
    [Fact]
    public void AClickOnATasksCategory_SearchesForThatCategory_AndDoesNotOpenTheTask()
    {
        const string category = "Backups";
        AppSession app = shared.ShowTasks();

        // The build machines lose a click now and then, so it is made until it has had an effect.
        bool searched = AppSession.Eventually(() =>
        {
            AppSession.Walk(app.Require("TaskList")).First(element => element.Is(ControlType.Text) && element.NameOrEmpty() == category).Click();
            return AppSession.Eventually(() => SearchText(app) == category, seconds: 3);
        });
        AutomationElement? details = app.Find("DetailsRunButton", 2000);
        app.Snapshot("category-clicked");

        Assert.True(searched, $"The search box holds '{SearchText(app)}' instead of the category that was clicked.");
        Assert.True(details is null, "The click on the category opened the details of the task as well.");
    }

    /// <summary>
    /// The arrow keys choose a folder without a click on it. The list then shows that folder, and
    /// the pane must not go on saying that it shows all tasks.
    /// </summary>
    [Fact]
    public void AFolderChosenWithTheArrowKeys_TakesTheMarkOffAllTasks()
    {
        AppSession app = shared.ShowTasks();
        app.Require("NavAllTasks").Press();
        Assert.True(AppSession.Eventually(() => AllTasksIsMarked(app) && app.SavedSetting("LastFolderPath") == @"\"), "The list does not show the tasks of all folders.");
        AutomationElement library = app.Find(element => element.Is(ControlType.TreeItem) && element.NameOrEmpty() == "Task Scheduler Library", 20000)
                                    ?? throw new InvalidOperationException("The library is not in the tree.");
        try
        {
            library.Focus();
            app.Window.WaitForTheForeground();
            Keyboard.Type(VirtualKeyShort.DOWN);

            Assert.True(AppSession.Eventually(() => app.SavedSetting("LastFolderPath") is { } folder && folder != @"\"), "The arrow key chose no folder.");
            bool unmarked = AppSession.Eventually(() => !AllTasksIsMarked(app), seconds: 5);
            app.Snapshot("folder-by-key");
            Assert.True(unmarked, "The pane says that the list shows all tasks, while it shows those of a folder.");
        }
        finally
        {
            app.Require("NavAllTasks").Press();
        }
    }

    /// <summary>What the search box holds. The text is in the text box inside of it.</summary>
    private static string SearchText(AppSession app) =>
        AppSession.Walk(app.Require("SearchBox")).First(element => element.Is(ControlType.Edit)).AsTextBox().Text;

    private static bool AllTasksIsMarked(AppSession app) => app.Require("NavAllTasks").Patterns.SelectionItem.Pattern.IsSelected.Value;
}
