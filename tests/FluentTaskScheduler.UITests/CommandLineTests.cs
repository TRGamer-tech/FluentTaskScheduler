using System.Diagnostics;
using System.IO.Compression;
using System.Text.Json;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Tools;
using FlaUI.UIA3;

namespace FluentTaskScheduler.UITests;

/// <summary>The published exe used the way a script uses it: no window, text as the answer, and an exit code.</summary>
public class CommandLineTests
{
    [Fact]
    public void List_PrintsTheTasksOfThisMachineAsJson()
    {
        using var tasks = new WindowsTasks();
        tasks.CreateDaily("Listed");

        var (exitCode, output) = Run("--list");

        Assert.Equal(0, exitCode);
        using var json = JsonDocument.Parse(output);
        var listed = json.RootElement.EnumerateArray().Single(task => task.GetProperty("Path").GetString() == tasks.PathOf("Listed"));
        Assert.Equal("Listed", listed.GetProperty("Name").GetString());
        Assert.Equal("Ready", listed.GetProperty("State").GetString());
    }

    [Fact]
    public void DisableAndEnable_SwitchTheTask()
    {
        using var tasks = new WindowsTasks();
        tasks.CreateDaily("Switched");

        Assert.Equal(0, Run("--disable", tasks.PathOf("Switched")).ExitCode);
        Assert.Equal("false", tasks.Value("Switched", "Settings", "Enabled"));

        // Task Scheduler leaves the element out of an enabled task, enabled being the default.
        Assert.Equal(0, Run("--enable", tasks.PathOf("Switched")).ExitCode);
        Assert.NotEqual("false", tasks.Value("Switched", "Settings", "Enabled"));
    }

    [Fact]
    public void Run_StartsTheTask()
    {
        using var tasks = new WindowsTasks();
        // Unquoted, as the command cannot have quotation marks. That takes a TEMP without spaces,
        // which Windows sees to by building it from the short form of the profile's path.
        string marker = Path.Combine(Path.GetTempPath(), "FtsUiTests_" + Guid.NewGuid().ToString("N")[..8] + ".txt");
        tasks.CreateDaily("Started", $"cmd.exe /c echo ran>{marker}");
        try
        {
            var (exitCode, output) = Run("--run", tasks.PathOf("Started"));

            Assert.Equal(0, exitCode);
            Assert.Contains("Started: " + tasks.PathOf("Started"), output);
            Assert.True(Retry.WhileFalse(() => IsWritten(marker), TimeSpan.FromSeconds(30)).Success, "The task never ran.");
        }
        finally
        {
            File.Delete(marker);
        }
    }

    // The file is there a moment before the shell of the task has written it and let go of it. It cannot be deleted until then.
    private static bool IsWritten(string file)
    {
        try
        {
            return File.Exists(file) && File.ReadAllText(file).Length > 0;
        }
        catch (IOException)
        {
            return false;
        }
    }

    /// <summary>
    /// The command line has no window, but it needs the app's texts all the same: the events in
    /// an exported history are named in words.
    /// </summary>
    [Fact]
    public void ExportHistory_WritesTheRunsOfATaskToACsvFile_WithTheEventsNamedInWords()
    {
        using var history = new HistoryLog();
        using var tasks = new WindowsTasks();
        tasks.CreateDaily("Exported");
        string file = Path.Combine(Path.GetTempPath(), "FtsUiTests_" + Guid.NewGuid().ToString("N")[..8] + ".csv");
        try
        {
            Assert.Equal(0, Run("--run", tasks.PathOf("Exported")).ExitCode);

            // The log is a moment behind what happens.
            string answer = "", csv = "";
            bool exported = Retry.WhileFalse(() =>
            {
                (int exitCode, answer) = Run("--export-history", tasks.PathOf("Exported"), "--output", file);
                csv = exitCode == 0 ? File.ReadAllText(file) : "";
                return csv.Contains(",102,Task Completed,Information,");
            }, TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(1)).Success;

            Assert.True(exported, $"The command answered '{answer}' and the file held: {csv}");
            Assert.StartsWith("Time,EventId,Event,Level,Action,ResultCode,User,InstanceId", csv);
            Assert.Equal(new byte[] { 0xEF, 0xBB, 0xBF }, File.ReadAllBytes(file).Take(3));
            Assert.Contains("Exported", answer);
        }
        finally
        {
            File.Delete(file);
        }
    }

    [Fact]
    public void ATaskThatDoesNotExist_IsAFailure()
    {
        var (exitCode, output) = Run("--run", @"\FtsUiTests_NoSuchTask");

        Assert.Equal(1, exitCode);
        Assert.Contains(@"Task not found: \FtsUiTests_NoSuchTask", output);
    }

    [Fact]
    public void ASwitchThatIsNotKnown_GetsTheUsageInsteadOfTheWindow()
    {
        var (exitCode, output) = Run("--frobnicate");

        Assert.Equal(2, exitCode);
        Assert.Contains("usage:", output);
    }

    /// <summary>
    /// An update the user put off stays downloaded in the installation's packages folder. The next
    /// start of the exe must not install it in place of the command it was started for, and must
    /// leave it there to be offered again.
    /// </summary>
    [Fact]
    public void AnUpdateThatWasPutOff_LeavesTheCommandToAnswer()
    {
        string root = Path.Combine(Path.GetTempPath(), "FtsUiTests_" + Guid.NewGuid().ToString("N")[..8]);
        try
        {
            // What Velopack's installer leaves: the updater, the app in "current" with a manifest of
            // the installed release, and in "packages" what has been downloaded since.
            string app = Path.Combine(root, "current");
            CopyFolder(Path.GetDirectoryName(AppSession.ExePath)!, app);
            File.WriteAllText(Path.Combine(app, "sq.version"), Nuspec("1.0.0"));
            string update = Path.Combine(root, "packages", "FluentTaskScheduler-99.0.0-full.nupkg");
            WritePackage(update, Nuspec("99.0.0"));
            // Velopack only starts the updater and leaves the rest to it; any program that ends by itself stands in.
            File.Copy(Path.Combine(Environment.SystemDirectory, "whoami.exe"), Path.Combine(root, "Update.exe"));

            var (exitCode, output) = RunExe(Path.Combine(app, "FluentTaskScheduler.exe"), "--list");

            Assert.True(output.TrimStart().StartsWith('['), $"--list ended with exit code {exitCode} and wrote '{output}' instead of the tasks.");
            Assert.Equal(0, exitCode);
            Assert.True(File.Exists(update), "The downloaded update is gone, so it cannot be offered again.");
        }
        finally
        {
            try { Directory.Delete(root, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    private static string Nuspec(string version) =>
        $"""<?xml version="1.0" encoding="utf-8"?><package><metadata><id>FluentTaskScheduler</id><version>{version}</version></metadata></package>""";

    private static void WritePackage(string path, string nuspec)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var package = ZipFile.Open(path, ZipArchiveMode.Create);
        using var writer = new StreamWriter(package.CreateEntry("FluentTaskScheduler.nuspec").Open());
        writer.Write(nuspec);
    }

    private static void CopyFolder(string from, string to)
    {
        foreach (string file in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories))
        {
            string copy = Path.Combine(to, Path.GetRelativePath(from, file));
            Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
            File.Copy(file, copy);
        }
    }

    /// <summary>
    /// The way a batch file keeps an answer or passes it on. The app borrows the console it was
    /// started from, and Windows turns its output to that console in doing so.
    /// </summary>
    [Fact]
    public void InABatchFile_TheAnswerGoesWhereItIsSent_AndTheExitCodeIsThere()
    {
        using var tasks = new WindowsTasks();
        tasks.CreateDaily("Täglich");
        string folder = Path.Combine(Path.GetTempPath(), "FtsUiTests_" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(folder);
        try
        {
            string script = Path.Combine(folder, "script.cmd"), list = Path.Combine(folder, "tasks.json");
            string piped = Path.Combine(folder, "piped.txt"), log = Path.Combine(folder, "log.txt");
            File.WriteAllLines(script,
            [
                "@echo off",
                $"\"{AppSession.ExePath}\" --list > \"{list}\"",
                "if not %ERRORLEVEL% == 0 exit /b 11",
                $"\"{AppSession.ExePath}\" --help | find \"usage\" > \"{piped}\"",
                $"echo Before> \"{log}\"",
                $"\"{AppSession.ExePath}\" --run \\FtsUiTests_NoSuchTask >> \"{log}\"",
                "exit /b %ERRORLEVEL%"
            ]);

            Assert.Equal(1, RunShell("cmd.exe", "/d", "/c", script));

            Assert.True(new FileInfo(list).Length > 0, "The file the tasks were sent to is empty.");
            using var json = JsonDocument.Parse(File.ReadAllBytes(list));
            Assert.Contains(tasks.PathOf("Täglich"), json.RootElement.EnumerateArray().Select(task => task.GetProperty("Path").GetString()));
            Assert.Contains("usage:", File.ReadAllText(piped));
            Assert.Equal(["Before", @"Task not found: \FtsUiTests_NoSuchTask"], File.ReadAllLines(log));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    /// <summary>
    /// PowerShell reads what it is piped in the code page of its console. The app has to answer in
    /// that one, and only knows it once it has borrowed the console.
    /// </summary>
    [Fact]
    public void InPowerShell_AnAnswerThatIsPassedOn_KeepsItsUmlauts()
    {
        string file = Path.Combine(Path.GetTempPath(), "FtsUiTests_" + Guid.NewGuid().ToString("N")[..8] + ".txt");
        try
        {
            int exitCode = RunShell("powershell.exe", "-NoProfile", "-NonInteractive", "-Command",
                $"& '{AppSession.ExePath}' --run '\\FtsUiTests_Täglich' | Set-Content -Encoding UTF8 '{file}'; exit $LASTEXITCODE");

            Assert.Equal(1, exitCode);
            Assert.Equal([@"Task not found: \FtsUiTests_Täglich"], File.ReadAllLines(file));
        }
        finally
        {
            File.Delete(file);
        }
    }

    /// <summary>
    /// The app is a windowed program, and those have no console. Started from one, it has to
    /// borrow it, or its answer goes nowhere.
    /// </summary>
    [Fact]
    public void StartedFromAConsole_TheAnswerAppearsThere() =>
        ShownInAConsole($"\"{AppSession.ExePath}\" --help", text => text.Contains("--list") && text.Contains("Exit code:"));

    /// <summary>"> nul" is how a script keeps a program quiet. The answer must not turn up in the console after all.</summary>
    [Fact]
    public void SentToNul_TheAnswerStaysAwayFromTheConsole()
    {
        // The exit code is only there once the app is done.
        string text = ShownInAConsole(
            $"\"{AppSession.ExePath}\" --frobnicate > nul & (if errorlevel 2 echo The app has answered.)",
            text => text.Contains("The app has answered."));

        Assert.DoesNotContain("usage:", text);
    }

    /// <summary>Runs a line of cmd in a console window, and returns what that shows as soon as it is <paramref name="complete"/>.</summary>
    private static string ShownInAConsole(string line, Func<string, bool> complete)
    {
        string title = "FtsCli_" + Guid.NewGuid().ToString("N")[..8];

        // Started through the shell, so the console gets a window of its own: handed this
        // process's redirected output, it would write there instead. Which program shows that
        // window (the classic console host or Windows Terminal) is up to Windows.
        using var console = Process.Start(new ProcessStartInfo("cmd.exe", $"/c \"title {title} & {line} & pause\"") { UseShellExecute = true })!;
        using var automation = new UIA3Automation();
        try
        {
            string text = "";
            bool isComplete = Retry.WhileFalse(() => complete(text = ConsoleText(automation, title)), TimeSpan.FromSeconds(30), TimeSpan.FromMilliseconds(500)).Success;

            Assert.True(isComplete, "The console showed: " + text);
            return text;
        }
        finally
        {
            // Ending cmd closes the classic console; a terminal window may have to be closed itself.
            console.Kill(entireProcessTree: true);
            try
            {
                ConsoleWindow(automation, title)?.Patterns.Window.PatternOrDefault?.Close();
            }
            catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or InvalidOperationException)
            {
                // It was still there a moment ago, and has closed by itself since.
            }
        }
    }

    private static AutomationElement? ConsoleWindow(UIA3Automation automation, string title) =>
        automation.GetDesktop().FindAllChildren().FirstOrDefault(candidate => candidate.NameOrEmpty().Contains(title));

    // The text area is a direct child in the classic console and sits deeper in Windows Terminal.
    private static string ConsoleText(UIA3Automation automation, string title)
    {
        if (ConsoleWindow(automation, title) is not { } window) return "";
        foreach (AutomationElement element in AppSession.Walk(window))
        {
            try
            {
                if (element.Patterns.Text.PatternOrDefault?.DocumentRange.GetText(-1) is { Length: > 0 } text) return text;
            }
            catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or InvalidOperationException)
            {
                // an element that went away while the window was being built
            }
        }
        return "";
    }

    /// <summary>Runs a shell with a console of its own that has no window, and returns its exit code.</summary>
    private static int RunShell(string shell, params string[] arguments)
    {
        using var process = Process.Start(new ProcessStartInfo(shell, arguments) { UseShellExecute = false, CreateNoWindow = true })!;
        if (!process.WaitForExit(TimeSpan.FromSeconds(60)))
        {
            process.Kill(entireProcessTree: true);
            Assert.Fail($"{shell} did not come to an end.");
        }
        return process.ExitCode;
    }

    private static (int ExitCode, string Output) Run(params string[] arguments) => RunExe(AppSession.ExePath, arguments);

    private static (int ExitCode, string Output) RunExe(string exe, params string[] arguments)
    {
        var startInfo = new ProcessStartInfo(exe) { RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true };
        foreach (string argument in arguments) startInfo.ArgumentList.Add(argument);

        using var process = Process.Start(startInfo)!;
        Task<string> output = process.StandardOutput.ReadToEndAsync();
        if (!process.WaitForExit(TimeSpan.FromSeconds(60)))
        {
            process.Kill(entireProcessTree: true);
            Assert.Fail($"'{string.Join(' ', arguments)}' did not end. A command must answer and exit, not open the window.");
        }
        return (process.ExitCode, output.Result);
    }
}
