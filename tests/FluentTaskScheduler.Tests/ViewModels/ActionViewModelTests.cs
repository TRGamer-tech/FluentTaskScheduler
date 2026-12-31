using FluentTaskScheduler.Scheduling;
using FluentTaskScheduler.ViewModels;

namespace FluentTaskScheduler.Tests.ViewModels;

public class ActionViewModelTests
{
    [Fact]
    public void TheListShows_WhatWasTyped()
    {
        var action = new ActionViewModel(new ActionDraft { SourceIndex = 0, Path = "old.exe" });
        var changed = new List<string?>();
        action.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        action.Path = "new.exe";
        action.Arguments = "--now";

        Assert.Equal("new.exe --now", action.Summary);
        Assert.Contains(nameof(ActionViewModel.Summary), changed);
    }

    /// <summary>A text box hands lines back with ends of its own: "\r", whatever they were before.</summary>
    [Theory]
    [InlineData("-Command Get-Date\nGet-Host")]
    [InlineData("-Command Get-Date\r\nGet-Host")]
    public void ArgumentsOfSeveralLines_StayAsTheyWere_OrGetTheLineEndsOfTaskScheduler(string arguments)
    {
        var stored = new ActionDraft { SourceIndex = 0, Path = "powershell.exe", Arguments = arguments };
        var action = new ActionViewModel(stored) { Arguments = "-Command Get-Date\rGet-Host" };
        Assert.Equal(stored, action.Build());

        action.Arguments += "\rGet-Location";

        Assert.Equal("-Command Get-Date\nGet-Host\nGet-Location", action.Build().Arguments);
    }

    [Fact]
    public void AnActionTheEditorCannotChange_IsListedAsUnsupported_AndBuildsIntoWhatItWas()
    {
        var stored = new ActionDraft { SourceIndex = 1, UnsupportedSummary = "ShowMessage" };
        var action = new ActionViewModel(stored);

        Assert.False(action.IsEditable);
        Assert.Equal(ActionText.Describe(stored), action.Summary);
        Assert.Equal(stored, action.Build());
    }
}
