using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;
using FluentTaskScheduler.Library;
using FluentTaskScheduler.Processes;
using FluentTaskScheduler.Tests.Integration;
using FluentTaskScheduler.Tests.Support;
using FluentTaskScheduler.ViewModels;

namespace FluentTaskScheduler.Tests.Processes;

public sealed class WindowsToolsTests
{
    [Fact]
    public void AProgramInAUtf8Console_StartsOnceTheCodePageIsSwitched_AndIsReadAsUtf8()
    {
        ProcessRequest request = WindowsTools.InUtf8Console(@"C:\Tools\tool.exe", "/a \"b c\"");

        Assert.Equal(WindowsTools.InSystemFolder("cmd.exe"), request.FileName);
        Assert.Equal($"/d /v:off /s /c \"\"{WindowsTools.InSystemFolder("chcp.com")}\" 65001 >nul & \"C:\\Tools\\tool.exe\" /a \"b c\"\"", request.Arguments);
        Assert.Equal(Encoding.UTF8, request.OutputEncoding);
    }
}

/// <summary>Runs real programs; Windows only.</summary>
public sealed class ProcessRunnerTests
{
    private const string SkipReason = "runs Windows programs";
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(30);
    private static readonly string Cmd = WindowsTools.InSystemFolder("cmd.exe");

    private readonly ProcessRunner _runner = new();
    private readonly ConcurrentQueue<ProcessOutput> _output = new();

    /// <summary>The lines as they ended up, without the states they went through while they were being written.</summary>
    private IEnumerable<ProcessOutput> Lines => _output.Where(line => line.IsComplete);

    /// <summary>
    /// Runs a command line of cmd in the UTF-8 console, by a cmd that starts there. The cmd that
    /// switches the console reads the line first, inside the pair of quotes it is wrapped in,
    /// which turns what the line quotes into unquoted text: cmd's special characters
    /// (&amp; | &lt; &gt; ^) must stay out of the line's own quotes, or that cmd acts on them
    /// itself, in the old code page.
    /// </summary>
    private Task<int> Run(string commandLine, CancellationToken cancellation = default) =>
        Run(WindowsTools.InUtf8Console(Cmd, $"/d /v:off /s /c \"{commandLine}\""), cancellation);

    private Task<int> Run(ProcessRequest request, CancellationToken cancellation = default) =>
        _runner.RunAsync(request, _output.Enqueue, cancellation).WaitAsync(Patience);

    [SkippableFact]
    public async Task WhatAProgramWrites_ArrivesIntact_InLanguagesTheCodePageOfThisMachineCannotShow()
    {
        Skip.IfNot(OperatingSystem.IsWindows(), SkipReason);

        int exitCode = await Run("echo Zürich 東京 Ελλάδα");

        Assert.Equal(0, exitCode);
        Assert.Equal([new ProcessOutput("Zürich 東京 Ελλάδα", IsError: false)], Lines);
    }

    [SkippableFact]
    public async Task WhatAScriptAndTheProgramsItStartsWrite_ArrivesIntact_InLanguagesTheCodePageOfThisMachineCannotShow()
    {
        Skip.IfNot(OperatingSystem.IsWindows(), SkipReason);
        using var folder = new TempFolder();
        string script = folder.File("script.ps1");
        ScriptFile.Write(script, "Write-Output 'Zürich 東京 Ελλάδα'\ncmd.exe /d /c echo Ελλάδα 東京 Zürich");

        // As the script editor runs the copy of its text.
        int exitCode = await Run(WindowsTools.InUtf8Console(WindowsTools.PowerShell, PowerShellCommand.ForFile(script)));

        Assert.Equal(0, exitCode);
        Assert.Contains(new ProcessOutput("Zürich 東京 Ελλάδα", IsError: false), Lines);
        Assert.Contains(new ProcessOutput("Ελλάδα 東京 Zürich", IsError: false), Lines);
    }

    [SkippableFact]
    public async Task WhatAConsoleToolWrites_ArrivesIntact_InLanguagesTheCodePageOfThisMachineCannotShow()
    {
        Skip.IfNot(OperatingSystem.IsWindows(), SkipReason);
        using var folder = new TempFolder();
        File.WriteAllText(folder.File("Zürich 東京 Ελλάδα.txt"), "");

        // ipconfig prints nothing a test could choose, so where stands in for it: where lists the files it finds by their full names.
        int exitCode = await Run(QuickAction.Tool("where.exe", $"/r \"{folder.Path}\" *"));

        Assert.Equal(0, exitCode);
        ProcessOutput line = Assert.Single(Lines);
        Assert.False(line.IsError);
        Assert.Equal("Zürich 東京 Ελλάδα.txt", Path.GetFileName(line.Text));
    }

    /// <summary>
    /// DISM writes in the OEM code page whatever its console is set to, and itself turns what that
    /// code page cannot represent into "?". The rest has to arrive as written.
    /// </summary>
    [SkippableFact]
    public async Task WhatDismWrites_ArrivesAsDismWroteIt_InTheCodePageOfWindows()
    {
        Skip.IfNot(OperatingSystem.IsWindows(), SkipReason);
        Skip.IfNot(SchedulerSandbox.IsElevated, "DISM needs an elevated token");
        using var folder = new TempFolder();
        string name = "Z" + LettersOfTheOemCodePage();

        // DISM names its log file when it fails, as it does at once for an image that does not exist.
        await Run(QuickAction.Dism($"/LogPath:\"{folder.File(name + ".log")}\" /Get-ImageInfo /ImageFile:\"{folder.File("none.wim")}\""));

        ProcessOutput logLine = Assert.Single(Lines, line => line.Text.Contains(".log"));
        Assert.Contains(name + ".log", logLine.Text);
    }

    // Letters beyond ASCII that the OEM code page of this Windows can represent, read from the request DISM gets.
    private static string LettersOfTheOemCodePage()
    {
        Encoding oem = Encoding.GetEncoding(QuickAction.Dism("").OutputEncoding.CodePage, EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback);
        string letters = new(Enumerable.Range(0xC0, 0x40).Select(code => (char)code).Where(letter =>
        {
            try { return oem.GetString(oem.GetBytes(letter.ToString())) == letter.ToString(); }
            catch (EncoderFallbackException) { return false; }
        }).Take(6).ToArray());
        Skip.If(letters.Length == 0, "The OEM code page of this Windows has no letters beyond ASCII to test with.");
        return letters;
    }

    [SkippableFact]
    public async Task WhatThePowerShellOfAnActionWrites_ArrivesIntact_InLanguagesTheCodePageOfThisMachineCannotShow()
    {
        Skip.IfNot(OperatingSystem.IsWindows(), SkipReason);

        int exitCode = await Run(QuickAction.PowerShell("Write-Output 'Zürich 東京 Ελλάδα'"));

        Assert.Equal(0, exitCode);
        Assert.Contains(new ProcessOutput("Zürich 東京 Ελλάδα", IsError: false), Lines);
    }

    [SkippableFact]
    public async Task OutputAndErrors_AreToldApart_AndEachKeepsItsOrder()
    {
        Skip.IfNot(OperatingSystem.IsWindows(), SkipReason);

        await Run("echo one& echo two& echo oops 1>&2& echo three");

        Assert.Equal(["one", "two", "three"], Lines.Where(line => !line.IsError).Select(line => line.Text.Trim()));
        Assert.Equal(["oops"], Lines.Where(line => line.IsError).Select(line => line.Text.Trim()));
    }

    [SkippableTheory]
    [InlineData(0)]
    [InlineData(3)]
    public async Task TheExitCode_IsThatOfTheCommand(int exitCode)
    {
        Skip.IfNot(OperatingSystem.IsWindows(), SkipReason);

        Assert.Equal(exitCode, await Run($"exit {exitCode}"));
    }

    [SkippableFact]
    public async Task Text_IsReportedWhenItIsWritten_NotOnlyOnceItsLineHasEnded()
    {
        Skip.IfNot(OperatingSystem.IsWindows(), SkipReason);

        string waitfor = WindowsTools.InSystemFolder("waitfor.exe");
        string signal = $"FtsTests{Guid.NewGuid():N}";

        // "set /p" writes its prompt without ending the line. The line ends when this test says
        // so, which it does once the prompt has been reported. A pause of a fixed length in the
        // command proved too short once: with every other test running beside this one, the
        // prompt was read two seconds late, together with the rest of its line.
        Task<int> run = Run($"set /p answer=Working... & \"{waitfor}\" /t 20 {signal} >nul & echo done");
        await WaitUntil(() => _output.Any(line => !line.IsComplete && line.Text.TrimEnd() == "Working..."));

        // Until the command has got as far as waiting, nobody hears the signal.
        while (await Task.WhenAny(run, Task.Delay(250)) != run)
        {
            using var send = Process.Start(new ProcessStartInfo(waitfor, $"/si {signal}") { UseShellExecute = false, CreateNoWindow = true })!;
            await send.WaitForExitAsync();
        }
        await run;

        Assert.Contains(Lines, line => line.Text.StartsWith("Working...") && line.Text.TrimEnd().EndsWith("done"));
    }

    [SkippableFact]
    public async Task AProgramThatAsksForInput_IsToldThereIsNone_InsteadOfWaitingForever()
    {
        Skip.IfNot(OperatingSystem.IsWindows(), SkipReason);

        await Run("set /p answer=Continue? & echo done");

        Assert.Contains(Lines, line => line.Text.Contains("done"));
    }

    [SkippableFact]
    public async Task Cancelling_EndsTheProgramAndWhatItStarted_AndTheRunIsCancelled()
    {
        Skip.IfNot(OperatingSystem.IsWindows(), SkipReason);
        using var cancel = new CancellationTokenSource();

        // waitfor is started by cmd, so stopping has to reach further than the program that was asked for.
        // Nothing ever sends the signal it waits for.
        Task<int> run = Run($"echo started& \"{WindowsTools.InSystemFolder("waitfor.exe")}\" /t 300 FtsTests{Guid.NewGuid():N}", cancel.Token);
        await WaitUntil(() => !_output.IsEmpty && Process.GetProcessesByName("waitfor").Length > 0);
        var watch = Stopwatch.StartNew();
        cancel.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run);

        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(10), $"Stopping took {watch.Elapsed}.");
        await WaitUntil(() => Process.GetProcessesByName("waitfor").Length == 0);
    }

    [SkippableFact]
    public async Task ARunThatIsCancelledBeforeItStarts_StartsNothing()
    {
        Skip.IfNot(OperatingSystem.IsWindows(), SkipReason);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Run("echo never", new CancellationToken(canceled: true)));

        Assert.Empty(_output);
    }

    [SkippableFact]
    public async Task AProgram_StartsInTheFolderTheRequestNames()
    {
        Skip.IfNot(OperatingSystem.IsWindows(), SkipReason);
        using var folder = new TempFolder();

        await Run(new ProcessRequest(Cmd, "/d /c type nul > started-here.txt") { WorkingDirectory = folder.Path });

        Assert.True(File.Exists(folder.File("started-here.txt")));
    }

    /// <summary>A program may start another that goes on running, as the action that restarts Explorer does. It must not hold on to the app's folder.</summary>
    [SkippableFact]
    public async Task AProgram_StartsInTheSystemFolder_UnlessTheRequestNamesAnother()
    {
        Skip.IfNot(OperatingSystem.IsWindows(), SkipReason);

        await Run("cd");

        Assert.Equal(Environment.SystemDirectory, Assert.Single(Lines).Text, ignoreCase: true);
    }

    [SkippableFact]
    public async Task AProgramThatDoesNotExist_FailsWithTheReasonWindowsGives()
    {
        Skip.IfNot(OperatingSystem.IsWindows(), SkipReason);
        var request = new ProcessRequest(@"C:\No such folder\no-such-program.exe");

        var failure = await Assert.ThrowsAsync<ProcessStartException>(() => _runner.RunAsync(request, _output.Enqueue, CancellationToken.None));

        Assert.Equal(request.FileName, failure.FileName);
        Assert.NotEmpty(failure.Message);
    }

    [SkippableFact]
    public async Task AProgramLeftBehindWithTheOutputStillOpen_DoesNotKeepTheRunFromEnding()
    {
        Skip.IfNot(OperatingSystem.IsWindows(), SkipReason);
        var watch = Stopwatch.StartNew();

        // "start /b" leaves ping running with the same output as cmd, which itself ends at once.
        int exitCode = await Run($"echo before& start /b \"\" \"{WindowsTools.InSystemFolder("ping.exe")}\" -n 20 127.0.0.1");

        Assert.Equal(0, exitCode);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(10), $"The run took {watch.Elapsed}.");
        Assert.Contains(Lines, line => line.Text.Trim() == "before");

        int count = _output.Count;
        await Task.Delay(TimeSpan.FromSeconds(3));
        Assert.Equal(count, _output.Count);
    }

    [SkippableFact]
    public async Task ProgramsThatWriteUtf16_AreReadWithTheEncodingTheRequestNames()
    {
        Skip.IfNot(OperatingSystem.IsWindows(), SkipReason);
        // cmd /u writes the output of its own commands as UTF-16, as sfc.exe does with everything.
        var request = new ProcessRequest(Cmd, "/u /c echo Zürich 東京") { OutputEncoding = Encoding.Unicode };

        await Run(request);

        Assert.Equal([new ProcessOutput("Zürich 東京", IsError: false)], Lines);
    }

    /// <summary>
    /// The quick action shows the last lines sfc writes as its findings, so they have to arrive
    /// with their text, however sfc ends them (ConsoleCodePageTests prints how it does).
    /// </summary>
    [SkippableFact]
    public async Task WhatSfcWrites_ArrivesAsLinesOfText()
    {
        Skip.IfNot(OperatingSystem.IsWindows(), SkipReason);
        // As the quick action runs it, but for its usage: a scan takes many minutes. Without
        // administrator rights sfc says that it needs them instead, which serves as well.
        ProcessRequest request = QuickAction.All.Single(action => action.Id == "SfcScannow").Request with { Arguments = "/?" };

        await Run(request);

        Assert.Contains(Lines, line => line.Text.Contains("sfc", StringComparison.OrdinalIgnoreCase));
    }

    private static async Task WaitUntil(Func<bool> condition)
    {
        var watch = Stopwatch.StartNew();
        while (!condition())
        {
            Assert.True(watch.Elapsed < Patience, "Timed out waiting.");
            await Task.Delay(50);
        }
    }
}
