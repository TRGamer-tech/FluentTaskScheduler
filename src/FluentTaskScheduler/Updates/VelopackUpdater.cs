using System.Runtime.InteropServices;
using Velopack;
using Velopack.Locators;
using Velopack.Sources;

namespace FluentTaskScheduler.Updates;

/// <summary>Updates the app from the project's releases on GitHub, with Velopack.</summary>
public sealed class VelopackUpdater : IUpdater
{
    // Releases are packed once per processor architecture, each as a channel of its own.
    private static readonly string Channel = RuntimeInformation.ProcessArchitecture == Architecture.Arm64 ? "win-arm64" : "win-x64";

    private readonly UpdateManager? _manager;

    public VelopackUpdater()
    {
        // Program starts Velopack and carries on without it when that fails. Then nothing
        // describes the installation, and there is nothing to update it with.
        if (!VelopackLocator.IsCurrentSet) return;

        _manager = new UpdateManager(
            new GithubSource(AppInfo.RepositoryUrl, accessToken: null, prerelease: false),
            new UpdateOptions { ExplicitChannel = Channel });
    }

    /// <summary>Also false for a copy the installer did not set up, such as a build run from its output folder.</summary>
    public bool CanUpdate => _manager is { IsInstalled: true };

    // Velopack keeps its downloads in the app's folder, or in the user's profile when this process
    // may not write there. In the latter case its updater asks for administrator rights by itself.
    public bool NeedsAdministrator =>
        VelopackLocator.IsCurrentSet
        && VelopackLocator.Current is { RootAppDir: { } folder, PackagesDir: { } downloads }
        && !downloads.StartsWith(folder, StringComparison.OrdinalIgnoreCase);

    /// <summary>Clears away what was downloaded for an update that has been installed, see <see cref="UpdaterFolder.DeleteInstalled"/>.</summary>
    public static void DeleteInstalledPackages(AppInfo app)
    {
        if (VelopackLocator.IsCurrentSet && VelopackLocator.Current.PackagesDir is { } packages)
            UpdaterFolder.DeleteInstalled(packages, app, (exception, problem) => Serilog.Log.Warning(exception, "{Problem}", problem));
    }

    public async Task<string?> DownloadLatestAsync(Action onProgress, CancellationToken cancellation)
    {
        // Velopack cannot be told to stop looking for a release; it is only no longer waited for.
        UpdateInfo? update = await Manager.CheckForUpdatesAsync().WaitAsync(cancellation);
        if (update is null) return null;

        onProgress();
        await Manager.DownloadUpdatesAsync(update, _ => onProgress(), cancellation);
        return update.TargetFullRelease.Version.ToString();
    }

    // Starts the updater, which waits for this process to end. No release is named: it installs
    // the newest one that has been downloaded.
    public Task StartInstallerAsync()
    {
        Manager.WaitExitThenApplyUpdates(null, silent: false, restart: true, []);
        return Task.CompletedTask;
    }

    private UpdateManager Manager => _manager ?? throw new InvalidOperationException("This copy of the app cannot update itself.");
}
