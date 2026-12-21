using FluentTaskScheduler.Scheduling;

namespace FluentTaskScheduler.ViewModels;

/// <summary>What a page can ask of the window it is shown in.</summary>
public interface IShellNavigator
{
    /// <summary>
    /// Switches to the task list and selects the task, scrolled into view. The list keeps the
    /// folder it shows if the task is in it, and otherwise shows the tasks of all folders.
    /// </summary>
    void ShowTask(string taskPath);

    /// <summary>Opens the task editor for a new task that starts out as <paramref name="template"/>, in the folder the task list shows.</summary>
    /// <returns>The path of the task that was created, or null when the user cancelled.</returns>
    Task<string?> CreateTaskAsync(TaskDraft template);

    /// <summary>Switches to the script editor, which shows whatever its view model holds.</summary>
    void ShowScriptEditor();
}
