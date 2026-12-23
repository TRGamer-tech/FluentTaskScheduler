using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace FluentTaskScheduler.UITests;

/// <summary>What Windows says about how power-efficiently it was asked to run a program.</summary>
internal static class PowerThrottling
{
    /// <summary>Whether the program asked for EcoQoS: it controls its execution speed, and has it throttled.</summary>
    public static bool IsOn(int processId)
    {
        using var process = Process.GetProcessById(processId);
        var state = new State { Version = 1 };
        if (!GetProcessInformation(process.Handle, ProcessPowerThrottling, ref state, (uint)Marshal.SizeOf<State>())) throw new Win32Exception();
        return (state.ControlMask & state.StateMask & ExecutionSpeed) != 0;
    }

    private const int ProcessPowerThrottling = 4;
    private const uint ExecutionSpeed = 0x1;

    [StructLayout(LayoutKind.Sequential)]
    private struct State
    {
        public uint Version;
        public uint ControlMask;
        public uint StateMask;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetProcessInformation(nint process, int informationClass, ref State information, uint size);
}
