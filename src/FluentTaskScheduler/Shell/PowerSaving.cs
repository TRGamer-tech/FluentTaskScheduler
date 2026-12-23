using System.ComponentModel;
using System.Runtime.InteropServices;

namespace FluentTaskScheduler.Shell;

/// <summary>
/// Asks Windows to run the app power-efficiently (EcoQoS) while nobody is looking at it. The
/// priority of the process stays as it is: the lowest one, which Task Manager's leaf stands for as
/// well, could hold up reminders and completion actions on a busy computer.
/// </summary>
internal static class PowerSaving
{
    private static bool _isOn;

    /// <summary>Switches it on, or leaves it to Windows again how fast the app runs. Call on the UI thread.</summary>
    public static void Set(bool on)
    {
        if (on == _isOn) return;

        var state = new PowerThrottlingState
        {
            Version = CurrentVersion,
            ControlMask = on ? ExecutionSpeed : 0,
            StateMask = on ? ExecutionSpeed : 0
        };
        if (!SetProcessInformation(GetCurrentProcess(), ProcessPowerThrottling, ref state, (uint)Marshal.SizeOf<PowerThrottlingState>()))
        {
            // Nothing the user asked for: the app runs on as before.
            Serilog.Log.Warning(new Win32Exception(Marshal.GetLastPInvokeError()), "Saving power could not be switched {State}", on ? "on" : "off");
            return;
        }
        _isOn = on;
    }

    private const int ProcessPowerThrottling = 4;
    private const uint CurrentVersion = 1;     // PROCESS_POWER_THROTTLING_CURRENT_VERSION
    private const uint ExecutionSpeed = 0x1;   // PROCESS_POWER_THROTTLING_EXECUTION_SPEED

    [StructLayout(LayoutKind.Sequential)]
    private struct PowerThrottlingState
    {
        public uint Version;
        public uint ControlMask;
        public uint StateMask;
    }

    [DllImport("kernel32.dll")]
    private static extern nint GetCurrentProcess();

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetProcessInformation(nint process, int informationClass, ref PowerThrottlingState information, uint size);
}
