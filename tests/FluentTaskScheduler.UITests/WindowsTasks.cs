using System.Diagnostics;
using System.Xml.Linq;

namespace FluentTaskScheduler.UITests;

/// <summary>
/// A throw-away folder in the machine's Task Scheduler, reached through schtasks.exe: the same
/// door any other program uses, and independent of the app under test.
/// </summary>
public sealed class WindowsTasks : IDisposable
{
    private static readonly XNamespace Ns = "http://schemas.microsoft.com/windows/2004/02/mit/task";

    /// <summary>A folder of its own, removed again with everything in it.</summary>
    public WindowsTasks() : this(@"\FtsUiTests_" + Guid.NewGuid().ToString("N")[..8])
    {
    }

    private WindowsTasks(string folder) => Folder = folder;

    /// <summary>
    /// The top folder, where the app puts a new task when no folder is selected. Nothing is cleaned
    /// up here: a test deletes its task itself, and gives it a name of its own, beginning with FtsUiTests_.
    /// </summary>
    public static WindowsTasks Root { get; } = new("");

    /// <summary>
    /// A folder under a name a user might have given it, for tasks that are to pass for a user's
    /// own. Like any other it is removed again with everything in it, which must never happen to
    /// a folder that was there before: where the machine already has one of that name, the answer
    /// is null.
    /// </summary>
    public static WindowsTasks? Named(string name) =>
        RunScript($"try {{ $null = $scheduler.GetFolder('\\{name}'); 'taken' }} catch {{ 'free' }}").Trim() == "free"
            ? new WindowsTasks(@"\" + name)
            : null;

    public string Folder { get; }

    public string PathOf(string name) => Folder + @"\" + name;

    public void Delete(string name) => TryRun($"/Delete /TN \"{PathOf(name)}\" /F", out _);

    /// <summary>Registers a task from task XML, the way an export from another machine would be.</summary>
    public void Create(string name, string xml)
    {
        string file = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".xml");
        File.WriteAllText(file, xml, System.Text.Encoding.Unicode);
        try
        {
            Run($"/Create /TN \"{PathOf(name)}\" /XML \"{file}\" /F");
        }
        finally
        {
            File.Delete(file);
        }
    }

    /// <summary>Registers a task that runs a command once a day, at night. The default command does nothing.</summary>
    /// <param name="command">Must not contain quotation marks.</param>
    public void CreateDaily(string name, string command = "cmd.exe /c exit 0") =>
        Run($"/Create /TN \"{PathOf(name)}\" /TR \"{command}\" /SC DAILY /ST 03:00 /F");

    public bool Exists(string name) => TryRun($"/Query /TN \"{PathOf(name)}\"", out _);

    /// <summary>Whether Task Scheduler may start the task: its definition says so unless it says otherwise.</summary>
    public bool IsEnabled(string name) => Value(name, "Settings", "Enabled") != "false";

    /// <summary>Starts the task now, from outside the app.</summary>
    public void Start(string name) => Run($"/Run /TN \"{PathOf(name)}\"");

    /// <summary>
    /// Has the alarm go off that the app set in Windows for the end of the task's snooze, as it
    /// would by itself at that moment.
    /// </summary>
    /// <returns>False if there is no such alarm.</returns>
    public bool SetOffSnoozeAlarm(string name) =>
        RunScript("try { $alarms = $scheduler.GetFolder('\\FluentTaskScheduler Snooze') } catch { exit }; " +
                  $"$alarms.GetTasks(1) | Where-Object {{ $_.Definition.RegistrationInfo.Documentation -eq '{PathOf(name)}' }} | " +
                  "ForEach-Object { $null = $_.Run($null); 'started' }").Trim() == "started";

    /// <summary>Ends the run of the task, if one is going on.</summary>
    public void Stop(string name) => TryRun($"/End /TN \"{PathOf(name)}\"", out _);

    /// <summary>Whether the task is running: schtasks /Run only asks Task Scheduler to start it.</summary>
    public bool IsRunning(string name) =>
        RunScript($"$scheduler.GetFolder('\\{Folder.TrimStart('\\')}').GetTask('{name}').State").Trim() == "4"; // TASK_STATE_RUNNING

    /// <summary>How many instances of the task are running side by side.</summary>
    public int CountInstances(string name) =>
        int.Parse(RunScript($"$scheduler.GetFolder('\\{Folder.TrimStart('\\')}').GetTask('{name}').GetInstances(0).Count").Trim());

    /// <summary>How many tasks of the folder are running.</summary>
    public int CountRunning() =>
        int.Parse(RunScript($"@($scheduler.GetFolder('\\{Folder.TrimStart('\\')}').GetTasks(1) | Where-Object {{ $_.State -eq 4 }}).Count").Trim()); // TASK_STATE_RUNNING

    /// <summary>The task's definition as Task Scheduler stores it.</summary>
    public XElement Definition(string name)
    {
        string xml = Run($"/Query /TN \"{PathOf(name)}\" /XML");
        return XElement.Parse(xml[xml.IndexOf("<Task", StringComparison.Ordinal)..]);
    }

    /// <summary>
    /// The arguments of the task's first action, line by line as they are stored. schtasks ends each
    /// line of its answer twice, so those of the definition have empty lines in between.
    /// </summary>
    public string Arguments(string name) =>
        RunScript($"[Console]::Out.Write($scheduler.GetFolder('\\{Folder.TrimStart('\\')}').GetTask('{name}').Definition.Actions.Item(1).Arguments)");

    /// <summary>The text of the element at <paramref name="path"/> below the task element, or null if it is not there.</summary>
    public string? Value(string name, params string[] path)
    {
        XElement? element = Definition(name);
        foreach (string step in path) element = element?.Element(Ns + step);
        return element?.Value;
    }

    public XElement? Element(string name, params string[] path)
    {
        XElement? element = Definition(name);
        foreach (string step in path) element = element?.Element(Ns + step);
        return element;
    }

    public void Dispose()
    {
        if (Folder.Length == 0) return;

        // schtasks has no command for folders; the scripting interface of Task Scheduler does. A
        // task that is still running is ended first: deleting it would leave its program running
        // into the tests that follow.
        string name = Folder.TrimStart('\\');
        RunScript($"try {{ $folder = $scheduler.GetFolder('\\{name}') }} catch {{ exit }}; " + // a test that registered nothing has no folder
                  $"$folder.GetTasks(1) | ForEach-Object {{ try {{ $_.Stop(0) }} catch {{ }}; $folder.DeleteTask($_.Name, 0) }}; " +
                  $"$scheduler.GetFolder('\\').DeleteFolder('{name}', 0)");
    }

    /// <summary>Every task on the machine, hidden ones included, with whether it is enabled.</summary>
    public static IReadOnlyDictionary<string, bool> EnabledStates()
    {
        string listing = RunScript(
            "function Walk($folder) { $folder.GetTasks(1) | ForEach-Object { '{0}|{1}' -f $_.Path, $_.Enabled }; " +
            "$folder.GetFolders(0) | ForEach-Object { Walk $_ } }; Walk $scheduler.GetFolder('\\')");

        var states = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        foreach (string line in listing.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            int separator = line.LastIndexOf('|');
            if (separator > 0) states[line[..separator]] = bool.Parse(line[(separator + 1)..]);
        }
        return states;
    }

    /// <summary>Runs PowerShell with <c>$scheduler</c> connected to Task Scheduler's scripting interface.</summary>
    private static string RunScript(string script)
    {
        using var process = Process.Start(new ProcessStartInfo("powershell.exe")
        {
            ArgumentList = { "-NoProfile", "-NonInteractive", "-Command", "$scheduler = New-Object -ComObject Schedule.Service; $scheduler.Connect(); " + script },
            RedirectStandardOutput = true,
            UseShellExecute = false,
            CreateNoWindow = true
        })!;
        string output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        return output;
    }

    private static string Run(string arguments) =>
        TryRun(arguments, out string output) ? output : throw new InvalidOperationException($"schtasks {arguments} failed: {output}");

    private static bool TryRun(string arguments, out string output)
    {
        using var process = Process.Start(new ProcessStartInfo("schtasks.exe", arguments)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        })!;
        string standardOutput = process.StandardOutput.ReadToEnd();
        string standardError = process.StandardError.ReadToEnd();
        process.WaitForExit();
        output = process.ExitCode == 0 ? standardOutput : standardError + standardOutput;
        return process.ExitCode == 0;
    }
}
