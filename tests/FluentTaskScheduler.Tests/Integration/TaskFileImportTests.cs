using System.Text;
using FluentTaskScheduler.Scheduling;
using FluentTaskScheduler.Settings;
using FluentTaskScheduler.Tests.Support;
using FluentTaskScheduler.ViewModels;
using Microsoft.Extensions.Time.Testing;

namespace FluentTaskScheduler.Tests.Integration;

/// <summary>
/// Task files as they lie on a disk, imported into the real Task Scheduler the way the app does it.
/// Task Scheduler itself writes UTF-16. Files written by hand, kept in a repository or made by other
/// tools are UTF-8 as a rule, and say so.
/// </summary>
[Collection(SchedulerSandbox.Collection)]
public sealed class TaskFileImportTests : IDisposable
{
    private const string Description = "Räumt nachts auf, 毎晩";

    private readonly TempFolder _folder = new();
    private readonly FakeTimeProvider _time = new();
    private readonly ScriptedFilePicker _files = new();
    private readonly SettingsStore _settings;

    public TaskFileImportTests() => _settings = new SettingsStore(_folder.Paths, _time);

    public void Dispose()
    {
        _settings.Dispose();
        _folder.Dispose();
    }

    [SkippableTheory]
    [InlineData("<?xml version=\"1.0\" encoding=\"UTF-16\"?>", "utf-16", true)]
    [InlineData("<?xml version=\"1.0\" encoding=\"UTF-8\"?>", "utf-8", false)]
    [InlineData("<?xml version=\"1.0\" encoding=\"UTF-8\"?>", "utf-8", true)]
    [InlineData("<?xml version=\"1.0\"?>", "utf-8", false)]
    [InlineData("", "utf-8", false)]
    public async Task ATaskFile_CanBeImported_WhateverItSaysAboutItsEncoding(string declaration, string encoding, bool byteOrderMark)
    {
        Skip.IfNot(SchedulerSandbox.IsElevated, "needs an elevated token");
        using var sandbox = new SchedulerSandbox();
        var store = new TaskStore();
        var app = new FakeAppLifetime { IsElevated = true };
        var snooze = new FakeSnoozeService();
        using var tasks = new TasksViewModel(store, new TaskRunner(store, new FakeSnoozeGate(), new RecordingNotifier()), _settings, new ScriptedPrompts(), _files, app,
            new InlineUiThread(), _time, new TaskEditorFactory(store, _settings, app, _files, new FakeNetworkProfiles(), _time, snooze), new TaskFolders(), new FakeTaskEventStream(), snooze)
        {
            FolderPath = sandbox.FolderPath
        };
        _files.Choice = _folder.File("Tidy up.xml");
        File.WriteAllText(_files.Choice, declaration + Environment.NewLine + TaskXml, encoding == "utf-16" ? Encoding.Unicode : new UTF8Encoding(byteOrderMark));

        ImportTaskViewModel? import = await tasks.BeginImportAsync();
        Assert.True(import is not null, $"The file was refused: {Record.Exception(() => store.Inspect(File.ReadAllText(_files.Choice)))?.Message}");
        import.AccountIndex = 1; // the current user; the file names no account
        Assert.True(await import.ImportAsync(), import.Problem);

        Assert.Equal(sandbox.PathOf("Tidy up"), import.ImportedPath);
        TaskDraft imported = store.Load(import.ImportedPath!);
        Assert.Equal(Description, imported.Description);
        Assert.Equal("cleanmgr.exe", Assert.Single(imported.Actions).Path);
    }

    private const string TaskXml = $"""
        <Task version="1.2" xmlns="http://schemas.microsoft.com/windows/2004/02/mit/task">
          <RegistrationInfo><Description>{Description}</Description></RegistrationInfo>
          <Triggers />
          <Settings><Enabled>true</Enabled></Settings>
          <Actions><Exec><Command>cleanmgr.exe</Command></Exec></Actions>
        </Task>
        """;
}
