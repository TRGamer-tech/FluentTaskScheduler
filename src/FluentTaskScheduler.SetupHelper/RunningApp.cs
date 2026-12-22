using System.Diagnostics;
using System.Security.Principal;

namespace FluentTaskScheduler.SetupHelper;

/// <summary>
/// The app of the user who installs, if it is running. Windows Installer closes the programs whose
/// files it replaces, but the first builds of 2.0.0 answer that by hiding their window, and their
/// files stay in use.
/// </summary>
internal static class RunningApp
{
    /// <summary>
    /// Asks the app to end and waits until it has. A version before 2.0 does not know the question,
    /// and Windows Installer can close it.
    /// </summary>
    /// <param name="name">The name of the app's process, which its own class SingleInstance is called with as well.</param>
    /// <returns>False if the app is still running once <paramref name="patience"/> is over.</returns>
    public static bool End(string name, TimeSpan patience)
    {
        var waited = Stopwatch.StartNew();
        string instance = $"{name}_{WindowsIdentity.GetCurrent().User}";
        if (!EventWaitHandle.TryOpenExisting(instance + "_Exit", out EventWaitHandle? exitRequested)) return true;
        using (exitRequested) exitRequested.Set();

        // The app holds this for as long as it runs.
        if (Mutex.TryOpenExisting(instance + "_Instance", out Mutex? running))
        {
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
            }
        }

        // It lets go a moment before its process is gone, and only then are its files free.
        while (IsThere(name))
        {
            if (waited.Elapsed > patience) return false;
            Thread.Sleep(50);
        }
        return true;
    }

    private static bool IsThere(string process)
    {
        using var self = Process.GetCurrentProcess();
        return Process.GetProcessesByName(process).Any(other => other.SessionId == self.SessionId);
    }
}
