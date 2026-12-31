using CommunityToolkit.Mvvm.ComponentModel;
using FluentTaskScheduler.Scheduling;

namespace FluentTaskScheduler.ViewModels;

/// <summary>One action in the task editor.</summary>
public sealed partial class ActionViewModel(ActionDraft source) : ObservableObject
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Summary))]
    private string _path = source.Path;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Summary))]
    private string _arguments = source.Arguments;

    [ObservableProperty] private string _workingDirectory = source.WorkingDirectory;

    /// <summary>False for an action type the editor only shows (it is saved back unchanged).</summary>
    public bool IsEditable => source.IsEditable;

    /// <summary>The action in one line, for the list of actions.</summary>
    public string Summary => ActionText.Describe(Build());

    public ActionDraft Build() => IsEditable
        ? source with { Path = Path, Arguments = ArgumentsAsStored(), WorkingDirectory = WorkingDirectory }
        : source;

    /// <summary>
    /// Arguments can go over several lines. A text box hands those back with line ends of its own:
    /// the task gets the ones Task Scheduler uses, and if nothing else is different, it keeps what it had.
    /// </summary>
    private string ArgumentsAsStored()
    {
        string entered = Arguments.ReplaceLineEndings("\n");
        return entered == source.Arguments.ReplaceLineEndings("\n") ? source.Arguments : entered;
    }
}
