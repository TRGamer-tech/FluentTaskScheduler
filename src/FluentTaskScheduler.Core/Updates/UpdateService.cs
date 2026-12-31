using FluentTaskScheduler.Localization;
using FluentTaskScheduler.ViewModels;

namespace FluentTaskScheduler.Updates;

/// <summary>
/// What the update library does for this copy of the app. The library reports failure with
/// exceptions of every kind, plain <see cref="Exception"/> included, and so may these methods.
/// </summary>
public interface IUpdater
{
    /// <summary>False when this copy cannot update itself, because the installer did not set it up.</summary>
    bool CanUpdate { get; }

    /// <summary>
    /// True when Windows will ask for administrator rights before an update is installed: the app
    /// is installed for all users, in a folder this process may not change.
    /// </summary>
    bool NeedsAdministrator { get; }

    /// <summary>Looks for a newer release and downloads it.</summary>
    /// <param name="onProgress">Called on any thread whenever something has arrived.</param>
    /// <param name="cancellation">Gives up, as nothing has arrived for too long.</param>
    /// <returns>The version that is now ready to be installed; null when the app is the newest.</returns>
    Task<string?> DownloadLatestAsync(Action onProgress, CancellationToken cancellation);

    /// <summary>
    /// Starts the installer for the downloaded release. It waits for this process to end, installs
    /// the release and starts the app again.
    /// </summary>
    Task StartInstallerAsync();
}

public enum UpdateStatus
{
    /// <summary>The app is the newest release.</summary>
    UpToDate,

    /// <summary>A newer release has been downloaded; a restart installs it.</summary>
    Ready,

    /// <summary>This copy of the app cannot update itself.</summary>
    Unavailable,

    /// <summary>Looking for the release or downloading it failed.</summary>
    Failed
}

/// <param name="Version">The release that is ready, when one is.</param>
/// <param name="Error">What went wrong, when the check failed.</param>
public sealed record UpdateCheck(UpdateStatus Status, string Version = "", string Error = "");

/// <summary>Keeps the app up to date: finds and downloads newer releases, and installs one when the user agrees to restart.</summary>
public sealed class UpdateService(IUpdater updater, IAppLifetime lifetime, TimeProvider? time = null)
{
    // A download may take as long as it needs, but not stand still for longer than this. On a connection
    // that broke while the computer slept nothing arrives any more, and nothing says so.
    private static readonly TimeSpan Patience = TimeSpan.FromMinutes(5);

    // An app that starts with Windows is often there before the computer is online.
    private static readonly TimeSpan[] PausesAfterStart = [TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(10), TimeSpan.FromHours(1)];

    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private readonly TaskCompletionSource<UpdateCheck> _firstThatWorked = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly object _gate = new();
    private Task<UpdateCheck>? _check;
    private Task<UpdateCheck>? _checkAfterStart;

    // Told apart by reference: everyone who waited for one check gets the same result, while a
    // later check that finds the same release again is a question of its own.
    private readonly HashSet<UpdateCheck> _offered = new(ReferenceEqualityComparer.Instance);

    /// <summary>
    /// Looks for a newer release and downloads it. A call made while a check is under way gets the
    /// result of that check. Failures come back as a result, never as an exception.
    /// </summary>
    public Task<UpdateCheck> CheckAsync()
    {
        lock (_gate)
        {
            if (_check is not { IsCompleted: false }) _check = RunCheckAsync();
            return _check;
        }
    }

    /// <summary>
    /// The check that is made when the app has started, and a few times more if it fails. Every
    /// caller gets the same result, however many windows are opened and whenever: that of the first
    /// check that worked, one the user asked for included, or else that of the last.
    /// </summary>
    public Task<UpdateCheck> CheckAfterStartAsync()
    {
        lock (_gate) return _checkAfterStart ??= CheckUntilOneWorksAsync();
    }

    private async Task<UpdateCheck> CheckUntilOneWorksAsync()
    {
        UpdateCheck check = await CheckAsync();
        foreach (TimeSpan pause in PausesAfterStart)
        {
            if (check.Status != UpdateStatus.Failed) break;
            await Task.WhenAny(Task.Delay(pause, _time), _firstThatWorked.Task);
            check = _firstThatWorked.Task.IsCompleted ? await _firstThatWorked.Task : await CheckAsync();
        }
        return check;
    }

    /// <summary>
    /// Asks whether to restart now so that the update <paramref name="check"/> downloaded gets
    /// installed, and does it if the user agrees. What one check found is offered once, however
    /// many got that check: the windows waiting for the check after start, or a check that was
    /// asked for while another was under way.
    /// </summary>
    public async Task OfferRestartAsync(IPrompts prompts, UpdateCheck check)
    {
        lock (_gate)
        {
            if (!_offered.Add(check)) return;
        }

        string question = Loc.Format("Dialog.UpdateAvailable.ContentFormat", check.Version);
        if (updater.NeedsAdministrator) question += "\n\n" + Loc.Get("Dialog.UpdateAvailable.NeedsAdministrator");

        bool restart = await prompts.ConfirmAsync(
            Loc.Get("Dialog.UpdateAvailable.Title"),
            question,
            Loc.Get("Dialog.UpdateAvailable.RestartNow"),
            declineText: Loc.Get("Dialog.Common.Later"));
        if (!restart) return;

        try
        {
            await updater.StartInstallerAsync();
        }
        catch (Exception ex)
        {
            Serilog.Log.Error(ex, "The installer for update {Version} could not be started", check.Version);
            await prompts.ShowErrorAsync(Loc.Get("Settings.UpdateApplyFailed.Content"));
            return;
        }

        // The installer is waiting for this process. Leaving the regular way lets everything save and stop first.
        lifetime.Exit();
    }

    private async Task<UpdateCheck> RunCheckAsync()
    {
        if (!updater.CanUpdate) return new UpdateCheck(UpdateStatus.Unavailable);

        using var patience = new CancellationTokenSource(Patience, _time);
        try
        {
            // On a pool thread: the library reads its package folder before it first awaits anything.
            string? version = await Task.Run(() => updater.DownloadLatestAsync(onProgress: () => patience.CancelAfter(Patience), patience.Token));
            UpdateCheck check = version is null ? new UpdateCheck(UpdateStatus.UpToDate) : new UpdateCheck(UpdateStatus.Ready, version);
            if (version is not null) Serilog.Log.Information("Update {Version} has been downloaded", version);

            _firstThatWorked.TrySetResult(check);
            return check;
        }
        catch (Exception ex)
        {
            // The library reports that it was canceled. That it took too long says more.
            if (patience.IsCancellationRequested) ex = new TimeoutException();

            // Being offline when the app starts is the usual reason, hence no more than a warning.
            Serilog.Log.Warning(ex, "The update check failed");
            return new UpdateCheck(UpdateStatus.Failed, Error: ex.Message);
        }
    }
}
