using System.Security.Principal;

namespace FluentTaskScheduler.SetupHelper;

/// <summary>
/// The app of the user who installs, if it is running. Windows Installer closes the programs whose
/// files it replaces, but version 2.0.0 answers that by hiding its window, and its files stay in use.
/// </summary>
internal static class RunningApp
{
    /// <summary>
    /// Asks the app to end and waits until it has. A version before 2.0 does not know the question,
    /// and Windows Installer can close it.
    /// </summary>
    /// <param name="name">What the app's own class SingleInstance is called with.</param>
    /// <returns>False if the app is still running once <paramref name="patience"/> is over.</returns>
    public static bool End(string name, TimeSpan patience)
    {
        name = $"{name}_{WindowsIdentity.GetCurrent().User}";
        if (!EventWaitHandle.TryOpenExisting(name + "_Exit", out EventWaitHandle? exitRequested)) return true;
        using (exitRequested) exitRequested.Set();

        // The app holds this for as long as it runs.
        if (!Mutex.TryOpenExisting(name + "_Instance", out Mutex? running)) return true;
        using (running)
        {
            try
            {
                if (!running.WaitOne(patience)) return false;
            }
            catch (AbandonedMutexException)
            {
                // It ended without letting go, which is ended all the same.
            }
            running.ReleaseMutex();
            return true;
        }
    }
}
