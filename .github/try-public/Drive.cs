using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Capturing;
using FlaUI.Core.Definitions;
using FlaUI.UIA3;

// drive start standard|admin <exe> [arguments]   starts a program, with or without administrator rights
// drive check <name>                             Settings, Check, and reads what the page says about updates
// drive wait <seconds> <name>                    waits for a dialog and reads it
// drive press <button>                           presses a button of the dialog that is open
// drive look <name> [process]                    reads what the app, or another program, shows
// drive answer <process> <name> <button>         presses a button of the question a program has open
// drive hide                                     closes the app's window
// drive rights <process>...                      who runs a program, and with which rights
// drive setup <msi> <name> [choice]              goes through an installer: Next, Install, Finish; changes nothing but the choice
var clock = Stopwatch.StartNew();
using var automation = new UIA3Automation();
string pictures = Environment.GetEnvironmentVariable("TRY_PICTURES") ?? ".";
Directory.CreateDirectory(pictures);

try
{
    switch (args[0])
    {
        case "start": Launcher.Start(args[1] == "standard", args[2], string.Join(' ', args.Skip(3))); return 0;
        case "check": Check(args[1]); return 0;
        case "wait": return ReadDialog(int.Parse(args[1]), args[2]) ? 0 : 3;
        case "press": Press(Require(args[1], 20)); Say($"pressed {args[1]}"); return 0;
        case "look": Look(args[1], args.Length > 2 ? args[2] : "FluentTaskScheduler"); return 0;
        case "answer": Answer(args[1], args[2], args[3]); return 0;
        case "hide": foreach (AutomationElement window in WindowsOf("FluentTaskScheduler")) window.AsWindow().Close(); Thread.Sleep(1500); Say($"closed the window, {WindowsOf("FluentTaskScheduler").Length} left"); return 0;
        case "rights": foreach (string process in args.Skip(1)) Launcher.ShowRights(process); return 0;
        case "setup": Setup(args[1], args[2], args.Length > 3 ? args[3] : null); return 0;
        default: throw new ArgumentException(args[0]);
    }
}
catch (Exception ex)
{
    Say(ex.ToString());
    TakePicture("failed-" + string.Join('-', args.Take(2)).Replace('\\', '_').Replace(':', '_'));
    return 1;
}

void Say(string text) => Console.WriteLine($"[{clock.Elapsed.TotalSeconds,5:0.0}] {text}");

AutomationElement[] WindowsOf(string process)
{
    int[] ids = [.. Process.GetProcessesByName(process).Select(p => p.Id)];
    return [.. automation.GetDesktop().FindAllChildren().Where(w => ids.Contains(w.Properties.ProcessId.ValueOrDefault))];
}

AutomationElement? Find(string id)
{
    foreach (AutomationElement window in WindowsOf("FluentTaskScheduler"))
    {
        try
        {
            if (window.FindFirstDescendant(by => by.ByAutomationId(id)) is { } found) return found;
        }
        catch (Exception) { /* It has just gone away. */ }
    }
    return null;
}

AutomationElement Require(string id, int seconds)
{
    var waited = Stopwatch.StartNew();
    while (waited.Elapsed.TotalSeconds < seconds)
    {
        if (Find(id) is { } found) return found;
        Thread.Sleep(300);
    }
    throw new InvalidOperationException($"'{id}' did not show up within {seconds} seconds.");
}

static void Press(AutomationElement element)
{
    if (element.Patterns.Invoke.IsSupported) element.Patterns.Invoke.Pattern.Invoke();
    else if (element.Patterns.SelectionItem.IsSupported) element.Patterns.SelectionItem.Pattern.Select();
    else element.Click();
}

static string NameOf(AutomationElement element)
{
    try { return element.Name ?? ""; } catch (Exception) { return ""; }
}

static string[] TextsOf(AutomationElement element) =>
    [.. element.FindAllDescendants(by => by.ByControlType(ControlType.Text)).Select(NameOf).Where(name => name.Length > 0)];

void Check(string name)
{
    Press(Require("NavSettings", 60));
    AutomationElement button = Require("CheckForUpdatesButton", 30);
    button.Patterns.ScrollItem.PatternOrDefault?.ScrollIntoView();
    foreach (string when in new[] { "before", "after 1 s", "after 15 s" })
    {
        foreach (AutomationElement window in WindowsOf("FluentTaskScheduler"))
            foreach (string text in TextsOf(window).Where(t => t.Contains("update", StringComparison.OrdinalIgnoreCase) || t.Contains("version", StringComparison.OrdinalIgnoreCase) || t.Contains("latest", StringComparison.OrdinalIgnoreCase)))
                Console.WriteLine($"          {when}: {text.ReplaceLineEndings(" / ")}");
        if (when == "before") { Press(button); Say("pressed Check"); Thread.Sleep(1000); }
        else if (when == "after 1 s") Thread.Sleep(14000);
    }
    TakePicture(name);
}

bool ReadDialog(int seconds, string name)
{
    var waited = Stopwatch.StartNew();
    while (waited.Elapsed.TotalSeconds < seconds)
    {
        // Every dialog of the app has its text in this element; its parent is the dialog.
        if (Find("ContentScrollViewer")?.Parent is { } dialog)
        {
            Thread.Sleep(700);
            Say($"a dialog after {waited.Elapsed.TotalSeconds:0} s:");
            foreach (string text in TextsOf(dialog).Take(45)) Console.WriteLine("          | " + text.ReplaceLineEndings(" / "));
            string[] buttons = [.. dialog.FindAllChildren(by => by.ByControlType(ControlType.Button)).Select(NameOf)];
            Console.WriteLine($"          buttons: {string.Join(", ", buttons)}");
            TakePicture(name);
            return true;
        }
        Thread.Sleep(500);
    }
    Say($"no dialog within {seconds} s");
    TakePicture(name);
    return false;
}

void Answer(string process, string name, string wanted)
{
    foreach (AutomationElement window in WindowsOf(process))
    {
        AutomationElement[] buttons = window.FindAllDescendants(by => by.ByControlType(ControlType.Button));
        Say($"\"{NameOf(window)}\": {string.Join(" | ", TextsOf(window)).ReplaceLineEndings(" ")}; buttons: {string.Join(", ", buttons.Select(NameOf))}");
        TakePicture(name);
        if (buttons.FirstOrDefault(b => NameOf(b).Replace("&", "") == wanted) is not { } button) continue;
        Press(button);
        Say($"-> {wanted}");
        return;
    }
    Say($"no window of {process} has a button {wanted}");
}

void Look(string name, string process)
{
    AutomationElement[] windows = WindowsOf(process);
    Say($"{windows.Length} window(s) of {process}");
    foreach (AutomationElement window in windows)
    {
        string[] texts = TextsOf(window);
        Console.WriteLine($"          \"{NameOf(window)}\", {texts.Length} texts, among them: {string.Join(" | ", texts.Take(25)).ReplaceLineEndings(" ")}");
        if (process != "FluentTaskScheduler") Console.WriteLine($"          buttons: {string.Join(", ", window.FindAllDescendants(by => by.ByControlType(ControlType.Button)).Select(NameOf))}");
    }
    TakePicture(name);
}

void Setup(string msi, string name, string? choose)
{
    using Process installer = Process.Start(new ProcessStartInfo("msiexec.exe", $"/i \"{msi}\" /l*v \"{Path.Combine(pictures, name)}.log\"") { UseShellExecute = true })!;
    int page = 0;
    var waited = Stopwatch.StartNew();
    string last = "";
    while (!installer.WaitForExit(400))
    {
        if (waited.Elapsed.TotalSeconds > 180) throw new InvalidOperationException("The installer did not finish within three minutes.");
        foreach (AutomationElement window in WindowsOf("msiexec"))
        {
            try
            {
                AutomationElement[] buttons = window.FindAllDescendants(by => by.ByControlType(ControlType.Button));
                AutomationElement? next = buttons.FirstOrDefault(b => b.IsEnabled && NameOf(b).Replace("&", "") is "Next" or "Next >" or "Install" or "Finish" or "Yes" or "OK");
                next = buttons.FirstOrDefault(b => b.IsEnabled && NameOf(b).Replace("&", "") is "Next" or "Next >") ?? next;
                string shown = string.Join(" | ", TextsOf(window)).ReplaceLineEndings(" ");
                if (next is null || shown == last) continue;
                last = shown;
                if (choose is not null && window.FindAllDescendants(by => by.ByControlType(ControlType.RadioButton)).FirstOrDefault(r => NameOf(r).Replace("&", "").Contains(choose)) is { } wanted)
                {
                    Say($"choosing {NameOf(wanted)}");
                    wanted.AsRadioButton().IsChecked = true;
                }

                Say($"page \"{NameOf(window)}\": {shown}");
                foreach (AutomationElement radio in window.FindAllDescendants(by => by.ByControlType(ControlType.RadioButton)))
                    Console.WriteLine($"          ({(radio.AsRadioButton().IsChecked ? "x" : " ")}) {NameOf(radio)}");
                foreach (AutomationElement box in window.FindAllDescendants(by => by.ByControlType(ControlType.CheckBox)))
                    Console.WriteLine($"          [{(box.AsCheckBox().IsChecked == true ? "x" : " ")}] {NameOf(box)}");
                TakePicture($"{name}-{++page}");
                Console.WriteLine($"          -> {NameOf(next)}");
                next.AsButton().Invoke();
            }
            catch (Exception ex) { Say("the page went away: " + ex.Message); }
        }
    }
    Say($"the installer ended with exit code {installer.ExitCode}");
}

void TakePicture(string name)
{
    try
    {
        foreach (AutomationElement window in WindowsOf("FluentTaskScheduler").Take(1)) window.AsWindow().SetForeground();
        Thread.Sleep(300);
        using CaptureImage picture = Capture.Screen();
        picture.ToFile(Path.Combine(pictures, name + ".png"));
    }
    catch (Exception ex) { Say("no picture: " + ex.Message); }
}

internal static class Launcher
{
    /// <summary>
    /// Starts a program the way a double-click does (<paramref name="standard"/>), or as administrator.
    /// This account is an administrator without the usual prompt, so a plain start has all its rights;
    /// the Administrators group is taken out of the token for a start without them.
    /// </summary>
    public static void Start(bool standard, string exe, string arguments)
    {
        if (!standard)
        {
            using Process? started = Process.Start(new ProcessStartInfo(exe, arguments) { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(exe)! });
            Console.WriteLine($"started as administrator: {exe} {arguments}, process {started?.Id}");
            return;
        }

        if (!SaferCreateLevel(2, 0x20000, 1, out nint level, 0)) throw new Win32Exception();
        if (!SaferComputeTokenFromLevel(level, 0, out nint token, 0, 0)) throw new Win32Exception();
        if (!ConvertStringSidToSid("S-1-16-8192", out nint medium)) throw new Win32Exception();
        var label = new MandatoryLabel { Sid = medium, Attributes = 0x20 };
        if (!SetTokenInformation(token, 25, ref label, Marshal.SizeOf<MandatoryLabel>() + GetLengthSid(medium))) throw new Win32Exception();

        var startup = new StartupInfo { Size = Marshal.SizeOf<StartupInfo>() };
        if (!CreateProcessAsUser(token, exe, $"\"{exe}\" {arguments}", 0, 0, false, 0, 0, Path.GetDirectoryName(exe)!, ref startup, out ProcessInformation process)) throw new Win32Exception();
        Console.WriteLine($"started without administrator rights: {exe} {arguments}, process {process.Id}");
    }

    public static void ShowRights(string name)
    {
        foreach (Process process in Process.GetProcessesByName(name))
        {
            nint handle = OpenProcess(0x1000, false, process.Id);
            if (handle == 0 || !OpenProcessToken(handle, 8, out nint token)) { Console.WriteLine($"  {name} {process.Id}: its rights cannot be read, error {Marshal.GetLastWin32Error()}"); continue; }
            GetTokenInformation(token, 18, out int type, 4, out _);
            GetTokenInformation(token, 20, out int elevated, 4, out _);
            using var user = new System.Security.Principal.WindowsIdentity(token);
            Console.WriteLine($"  {name} {process.Id}: {user.Name}, {(elevated != 0 ? "as administrator" : "without administrator rights")} (token type {type})");
        }
    }

    [DllImport("kernel32", SetLastError = true)] private static extern nint OpenProcess(int access, bool inherit, int id);
    [DllImport("advapi32", SetLastError = true)] private static extern bool OpenProcessToken(nint process, int access, out nint token);
    [DllImport("advapi32", SetLastError = true)] private static extern bool GetTokenInformation(nint token, int information, out int value, int size, out int needed);

    [StructLayout(LayoutKind.Sequential)]
    private struct MandatoryLabel { public nint Sid; public int Attributes; }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct StartupInfo
    {
        public int Size; public string? Reserved; public string? Desktop; public string? Title;
        public int X, Y, Width, Height, CharsX, CharsY, Fill, Flags; public short Show, ReservedSize; public nint Reserved2, Input, Output, Error;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ProcessInformation { public nint Process, Thread; public int Id, ThreadId; }

    [DllImport("advapi32", SetLastError = true)] private static extern bool SaferCreateLevel(int scope, int level, int open, out nint handle, nint reserved);
    [DllImport("advapi32", SetLastError = true)] private static extern bool SaferComputeTokenFromLevel(nint level, nint inToken, out nint outToken, int flags, nint reserved);
    [DllImport("advapi32", SetLastError = true, CharSet = CharSet.Unicode)] private static extern bool ConvertStringSidToSid(string text, out nint sid);
    [DllImport("advapi32")] private static extern int GetLengthSid(nint sid);
    [DllImport("advapi32", SetLastError = true)] private static extern bool SetTokenInformation(nint token, int information, ref MandatoryLabel label, int size);
    [DllImport("advapi32", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CreateProcessAsUser(nint token, string exe, string commandLine, nint process, nint thread, bool inherit, int flags, nint environment, string folder, ref StartupInfo startup, out ProcessInformation information);
}
