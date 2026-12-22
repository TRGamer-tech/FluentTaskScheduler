using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;

namespace FluentTaskScheduler.UITests;

/// <summary>The part of Windows that closes programs for an installer which is about to replace their files.</summary>
internal static class RestartManager
{
    /// <summary>Asks the programs that use a file to end and gives them the half minute that Windows Installer gives them.</summary>
    public static void CloseProgramsThatUse(string file)
    {
        Check(RmStartSession(out uint session, 0, new StringBuilder(SessionKeyLength + 1)));
        try
        {
            Check(RmRegisterResources(session, 1, [file], 0, 0, 0, 0));
            Check(RmShutdown(session, 0, 0));
        }
        finally
        {
            RmEndSession(session);
        }
    }

    private static void Check(int error)
    {
        if (error != 0) throw new Win32Exception(error);
    }

    private const int SessionKeyLength = 32;

    [DllImport("rstrtmgr.dll", CharSet = CharSet.Unicode)]
    private static extern int RmStartSession(out uint session, int flags, StringBuilder sessionKey);

    [DllImport("rstrtmgr.dll", CharSet = CharSet.Unicode)]
    private static extern int RmRegisterResources(uint session, uint fileCount, string[] files, uint processCount, nint processes, uint serviceCount, nint services);

    [DllImport("rstrtmgr.dll")]
    private static extern int RmShutdown(uint session, uint flags, nint reportProgress);

    [DllImport("rstrtmgr.dll")]
    private static extern int RmEndSession(uint session);
}
