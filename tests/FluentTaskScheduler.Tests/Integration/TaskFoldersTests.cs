using FluentTaskScheduler.Scheduling;
using Microsoft.Win32.TaskScheduler;

namespace FluentTaskScheduler.Tests.Integration;

/// <summary>Folder operations against the real Task Scheduler, inside a throw-away folder.</summary>
[Collection(SchedulerSandbox.Collection)]
public class TaskFoldersTests
{
    private const string NeedsElevation = "needs an elevated token";
    private readonly TaskFolders _folders = new();
    private readonly TaskStore _store = new();

    [SkippableFact]
    public void Folders_AreListedParentsFirst_AndCanBeCreatedNested()
    {
        Skip.IfNot(SchedulerSandbox.IsElevated, NeedsElevation);
        using var sandbox = new SchedulerSandbox();

        _folders.Create(sandbox.FolderPath + @"\A\B");

        var listed = _folders.GetFolders().ToList();
        Assert.Equal("\\", listed[0]);
        int parent = listed.IndexOf(sandbox.FolderPath + @"\A"), child = listed.IndexOf(sandbox.FolderPath + @"\A\B");
        Assert.True(parent > 0 && child > parent, "The nested folders are missing or out of order.");
    }

    [SkippableFact]
    public void MovingATask_KeepsItsDefinitionAndItsAccount()
    {
        Skip.IfNot(SchedulerSandbox.IsElevated, NeedsElevation);
        using var sandbox = new SchedulerSandbox();
        var task = sandbox.Folder.RegisterTaskDefinition("Mover", SampleTasks.Rich(sandbox.Service), TaskCreation.CreateOrUpdate, "SYSTEM", null, TaskLogonType.ServiceAccount);
        TaskDraft before = _store.Load(task.Path);

        string moved = _folders.MoveTask(task.Path, sandbox.FolderPath + @"\Target").To;

        Assert.Equal(sandbox.FolderPath + @"\Target\Mover", moved);
        Assert.False(_store.Exists(task.Path));
        Assert.Equal(before, _store.Load(moved));
        Assert.Equal(TaskAccount.System, _store.Load(moved).Account);
    }

    [SkippableFact]
    public void RenamingAndMoving_KeepWhoMayUseATask()
    {
        Skip.IfNot(SchedulerSandbox.IsElevated, NeedsElevation);
        using var sandbox = new SchedulerSandbox();
        var task = sandbox.Folder.RegisterTaskDefinition("Shared", SampleTasks.Simple(sandbox.Service));
        string list = TaskAccessList.Of(task);
        TaskAccessList.Give(task, list.Insert(list.IndexOf('('), "(A;;FRFX;;;BU)")); // all users may see and start it
        List<string> rights = TaskAccessList.Entries(TaskAccessList.Of(task));
        Assert.Contains(rights, entry => entry.EndsWith(";;;BU)", StringComparison.Ordinal));

        string path = _store.Save(_store.Load(task.Path) with { Name = "Renamed" }, sandbox.FolderPath, task.Path);
        Assert.Empty(MissingFrom(path));
        path = _store.Save(_store.Load(path) with { Name = "RENAMED" }, sandbox.FolderPath, path); // by way of another name
        Assert.Empty(MissingFrom(path));
        TaskMove move = _folders.MoveTask(path, sandbox.FolderPath + @"\Target");
        Assert.False(move.LostRights);
        Assert.Empty(MissingFrom(move.To));
        move = Assert.Single(_folders.MoveFolder(sandbox.FolderPath + @"\Target", sandbox.FolderPath + @"\Elsewhere"));
        Assert.False(move.LostRights);
        Assert.Empty(MissingFrom(move.To));

        IEnumerable<string> MissingFrom(string taskPath) => rights.Except(TaskAccessList.Entries(TaskAccessList.Of(sandbox.Service.GetTask(taskPath))));
    }

    [SkippableFact]
    public void ATaskThatStartsWheneverItIsRegistered_StartsNeitherWhenItMoves_NorWhenATaskItStartsDid()
    {
        Skip.IfNot(SchedulerSandbox.IsElevated, NeedsElevation);
        using var sandbox = new SchedulerSandbox();
        string moving = Register("Moving"), following = Register("Following");
        for (int i = 0; i < 60 && (LastRun(moving) is null || LastRun(following) is null); i++) Thread.Sleep(500);
        Assert.NotNull(LastRun(moving)); // it does start then
        DateTime? started = LastRun(following);
        Assert.NotNull(started);
        Thread.Sleep(1500); // so that another start has another time

        string moved = _folders.MoveTask(moving, sandbox.FolderPath + @"\Target").To;
        _store.SetCompletionActions(following, new CompletionActions { Enabled = true, OnSuccess = [moved] });
        Thread.Sleep(5000);

        Assert.Null(LastRun(moved));
        Assert.False(LastRun(following) > started, "The task whose completion actions followed the other one ran again.");
        Assert.Equal([moved], _store.GetCompletionActions(following).OnSuccess);
        Assert.Equal("Simple", _store.Load(following).Description);

        string Register(string name)
        {
            var definition = SampleTasks.Simple(sandbox.Service);
            definition.Triggers.Add(new RegistrationTrigger());
            return sandbox.Folder.RegisterTaskDefinition(name, definition).Path;
        }

        DateTime? LastRun(string path) => _store.GetTask(path)?.LastRunTime;
    }

    [SkippableFact]
    public void MovingATask_OntoAnotherOfTheSameName_IsRefused_AndBothStay()
    {
        Skip.IfNot(SchedulerSandbox.IsElevated, NeedsElevation);
        using var sandbox = new SchedulerSandbox();
        var task = sandbox.Folder.RegisterTaskDefinition("Twin", SampleTasks.Simple(sandbox.Service));
        var other = SampleTasks.Simple(sandbox.Service);
        other.RegistrationInfo.Description = "Was there first";
        sandbox.Folder.CreateFolder("Target").RegisterTaskDefinition("Twin", other);

        Assert.Throws<TaskExistsException>(() => _folders.MoveTask(task.Path, sandbox.FolderPath + @"\Target"));

        Assert.True(_store.Exists(task.Path));
        Assert.Equal("Was there first", _store.Load(sandbox.FolderPath + @"\Target\Twin").Description);
    }

    [SkippableFact]
    public void ATaskThatMayNotBeRemovedFromItsFolder_IsNotMoved_AndLeavesNoCopy()
    {
        Skip.IfNot(SchedulerSandbox.IsElevated, NeedsElevation);
        using var sandbox = new SchedulerSandbox();
        var task = sandbox.RegisterUndeletable(sandbox.Folder, "Kept");

        Assert.Throws<TaskAccessDeniedException>(() => _folders.MoveTask(task.Path, sandbox.FolderPath + @"\Target"));

        Assert.True(_store.Exists(task.Path));
        Assert.False(_store.Exists(sandbox.FolderPath + @"\Target\Kept"));
    }

    [SkippableFact]
    public void MovingAFolder_LeavesATaskThatMayNotBeRemoved_AndMovesTheRest()
    {
        Skip.IfNot(SchedulerSandbox.IsElevated, NeedsElevation);
        using var sandbox = new SchedulerSandbox();
        var old = sandbox.Folder.CreateFolder("Old");
        old.RegisterTaskDefinition("Free", SampleTasks.Simple(sandbox.Service));
        sandbox.RegisterUndeletable(old, "Kept");

        var partly = Assert.Throws<FolderPartlyMovedException>(() => _folders.MoveFolder(sandbox.FolderPath + @"\Old", sandbox.FolderPath + @"\New"));

        Assert.IsType<TaskAccessDeniedException>(partly.InnerException);
        Assert.Equal([new TaskMove(sandbox.FolderPath + @"\Old\Free", sandbox.FolderPath + @"\New\Free")], partly.Moved);
        Assert.True(_store.Exists(sandbox.FolderPath + @"\New\Free"));
        Assert.False(_store.Exists(sandbox.FolderPath + @"\Old\Free"));
        Assert.True(_store.Exists(sandbox.FolderPath + @"\Old\Kept"));
        Assert.False(_store.Exists(sandbox.FolderPath + @"\New\Kept"));
    }

    [SkippableFact]
    public void ATaskThatNeedsThePasswordOfItsAccount_StaysWhereItIs_AndTheRestOfItsFolderMoves()
    {
        Skip.IfNot(SchedulerSandbox.IsElevated, NeedsElevation);
        using var sandbox = new SchedulerSandbox();
        using var user = new TemporaryUser();
        string old = sandbox.FolderPath + @"\Old", moved = sandbox.FolderPath + @"\New";
        var folder = sandbox.Folder.CreateFolder("Old");
        folder.RegisterTaskDefinition("Free", SampleTasks.Simple(sandbox.Service));
        folder.RegisterTaskDefinition("Stored", SampleTasks.Simple(sandbox.Service), TaskCreation.CreateOrUpdate, user.Name, user.Password, TaskLogonType.Password);

        Assert.Equal(old + @"\Stored", Assert.Throws<TaskNeedsPasswordException>(() => _folders.MoveTask(old + @"\Stored", sandbox.FolderPath)).Path);
        // Only the case changes: the folder cannot be there under both names.
        Assert.Throws<TaskNeedsPasswordException>(() => _folders.MoveFolder(old, sandbox.FolderPath + @"\OLD"));
        Assert.True(_store.Exists(old + @"\Free"));
        Assert.Equal([old], _folders.GetFolders().Where(path => path.StartsWith(sandbox.FolderPath + @"\", StringComparison.Ordinal)));

        var partly = Assert.Throws<FolderPartlyMovedException>(() => _folders.MoveFolder(old, moved));

        Assert.IsType<TaskNeedsPasswordException>(partly.InnerException);
        Assert.Equal([new TaskMove(old + @"\Free", moved + @"\Free")], partly.Moved);
        Assert.True(_store.Exists(old + @"\Stored"));
        Assert.False(_store.Exists(moved + @"\Stored"));

        // With nothing left that can move, the folder stays as it is.
        Assert.Throws<TaskNeedsPasswordException>(() => _folders.MoveFolder(old, sandbox.FolderPath + @"\Newer"));
        Assert.DoesNotContain(sandbox.FolderPath + @"\Newer", _folders.GetFolders());
    }

    [SkippableFact]
    public void RenamingAFolder_TakesItsTasksAndSubFoldersAlong()
    {
        Skip.IfNot(SchedulerSandbox.IsElevated, NeedsElevation);
        using var sandbox = new SchedulerSandbox();
        var old = sandbox.Folder.CreateFolder("Old");
        old.RegisterTaskDefinition("One", SampleTasks.Simple(sandbox.Service));
        old.CreateFolder("Inner").RegisterTaskDefinition("Two", SampleTasks.Rich(sandbox.Service));

        IReadOnlyList<TaskMove> moved = _folders.MoveFolder(sandbox.FolderPath + @"\Old", sandbox.FolderPath + @"\New");

        Assert.True(_store.Exists(sandbox.FolderPath + @"\New\One"));
        Assert.True(_store.Exists(sandbox.FolderPath + @"\New\Inner\Two"));
        Assert.DoesNotContain(sandbox.FolderPath + @"\Old", _folders.GetFolders());
        Assert.Equal(
        [
            new TaskMove(sandbox.FolderPath + @"\Old\One", sandbox.FolderPath + @"\New\One"),
            new TaskMove(sandbox.FolderPath + @"\Old\Inner\Two", sandbox.FolderPath + @"\New\Inner\Two")
        ], moved);
    }

    [SkippableFact]
    public void ChangingOnlyTheCaseOfItsName_RenamesTheFolder()
    {
        Skip.IfNot(SchedulerSandbox.IsElevated, NeedsElevation);
        using var sandbox = new SchedulerSandbox();
        sandbox.Folder.CreateFolder("jobs").RegisterTaskDefinition("One", SampleTasks.Simple(sandbox.Service));

        IReadOnlyList<TaskMove> moved = _folders.MoveFolder(sandbox.FolderPath + @"\jobs", sandbox.FolderPath + @"\Jobs");

        Assert.Equal([sandbox.FolderPath + @"\Jobs"], _folders.GetFolders().Where(path => path.StartsWith(sandbox.FolderPath + @"\", StringComparison.Ordinal)));
        Assert.True(_store.Exists(sandbox.FolderPath + @"\Jobs\One"));
        // The task goes by way of a folder with a name of its own, so it moves twice.
        Assert.Equal(sandbox.FolderPath + @"\jobs\One", moved[0].From);
        Assert.Equal(sandbox.FolderPath + @"\Jobs\One", moved[^1].To);
    }

    [SkippableFact]
    public void AFolderCannotBeMovedIntoItself_OrOntoAnExistingOne()
    {
        Skip.IfNot(SchedulerSandbox.IsElevated, NeedsElevation);
        using var sandbox = new SchedulerSandbox();
        sandbox.Folder.CreateFolder("A").RegisterTaskDefinition("Keep", SampleTasks.Simple(sandbox.Service));
        sandbox.Folder.CreateFolder("B");

        Assert.Throws<InvalidOperationException>(() => _folders.MoveFolder(sandbox.FolderPath + @"\A", sandbox.FolderPath + @"\A\Sub"));
        Assert.Equal(sandbox.FolderPath + @"\B", Assert.Throws<FolderExistsException>(() => _folders.MoveFolder(sandbox.FolderPath + @"\A", sandbox.FolderPath + @"\B")).Path);

        Assert.True(_store.Exists(sandbox.FolderPath + @"\A\Keep"));
    }

    [SkippableFact]
    public void DeletingAFolder_RemovesItWithEverythingInIt()
    {
        Skip.IfNot(SchedulerSandbox.IsElevated, NeedsElevation);
        using var sandbox = new SchedulerSandbox();
        var doomed = sandbox.Folder.CreateFolder("Doomed");
        doomed.RegisterTaskDefinition("One", SampleTasks.Simple(sandbox.Service));
        doomed.CreateFolder("Inner").RegisterTaskDefinition("Two", SampleTasks.Simple(sandbox.Service));

        _folders.Delete(sandbox.FolderPath + @"\Doomed");

        Assert.DoesNotContain(_folders.GetFolders(), path => path.StartsWith(sandbox.FolderPath + @"\Doomed", StringComparison.OrdinalIgnoreCase));
        Assert.False(_store.Exists(sandbox.FolderPath + @"\Doomed\One"));
    }

    [Fact]
    public void TheRootFolder_CanNeitherBeDeletedNorMoved()
    {
        Assert.Throws<InvalidOperationException>(() => _folders.Delete("\\"));
        Assert.Throws<InvalidOperationException>(() => _folders.MoveFolder("\\", @"\Elsewhere"));
    }
}
