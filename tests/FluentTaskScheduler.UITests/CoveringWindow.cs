using System.ComponentModel;
using System.Drawing;
using System.Runtime.InteropServices;

namespace FluentTaskScheduler.UITests;

/// <summary>
/// A window of the test's own that lies over a place on the screen until it is disposed of: to the
/// app it is the window of another program, the one the user works in. It lives on a thread of its
/// own that takes its messages, as Windows takes a window that does not for one that hangs.
/// </summary>
internal sealed class CoveringWindow : IDisposable
{
    private readonly Thread _thread;
    private readonly nint _window;

    public CoveringWindow(Rectangle place)
    {
        var made = new TaskCompletionSource<nint>();
        _thread = new Thread(() => Live(place, made)) { IsBackground = true };
        _thread.Start();
        _window = made.Task.GetAwaiter().GetResult();
    }

    /// <summary>Brings it to the foreground, in front of the app.</summary>
    /// <returns>False if Windows did not let it.</returns>
    public bool TakeTheForeground() => TopLevelWindows.BringToFront(_window);

    public void Dispose()
    {
        TopLevelWindows.Close(_window);
        _thread.Join(TimeSpan.FromSeconds(5));
    }

    private static void Live(Rectangle place, TaskCompletionSource<nint> made)
    {
        nint window = CreateWindowExW(ToolWindow, "#32770", "Covers the app", Popup | Visible, place.X, place.Y, place.Width, place.Height, 0, 0, 0, 0);
        if (window == 0)
        {
            made.SetException(new Win32Exception());
            return;
        }
        made.SetResult(window);

        while (GetMessageW(out Message message, 0, 0, 0) > 0 && message.Id != CloseMessage) DispatchMessageW(ref message);
        DestroyWindow(window);
    }

    private const uint ToolWindow = 0x00000080; // WS_EX_TOOLWINDOW: no button in the taskbar
    private const uint Popup = 0x80000000;      // WS_POPUP
    private const uint Visible = 0x10000000;    // WS_VISIBLE
    private const uint CloseMessage = 0x0010;   // WM_CLOSE

    [StructLayout(LayoutKind.Sequential)]
    private struct Message
    {
        public nint Window;
        public uint Id;
        public nuint WParam;
        public nint LParam;
        public uint Time;
        public Point Pointer;
        public uint Reserved;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern nint CreateWindowExW(uint extendedStyle, string className, string? title, uint style,
        int x, int y, int width, int height, nint parent, nint menu, nint module, nint parameter);

    [DllImport("user32.dll")]
    private static extern int GetMessageW(out Message message, nint window, uint first, uint last);

    [DllImport("user32.dll")]
    private static extern nint DispatchMessageW(ref Message message);

    [DllImport("user32.dll")]
    private static extern bool DestroyWindow(nint window);
}
