using System.Diagnostics;

namespace FluentTaskScheduler.Tests.Integration;

/// <summary>Another user of this computer, who exists for as long as a test takes. It takes an elevated token to create one.</summary>
internal sealed class TemporaryUser : IDisposable
{
    public string Name { get; } = "ftstest" + Guid.NewGuid().ToString("N")[..5];
    public string Password { get; } = "Ft5!" + Guid.NewGuid().ToString("N")[..9]; // net.exe asks for confirmation above 14 characters

    public TemporaryUser()
    {
        var (exitCode, output) = Net($"user {Name} {Password} /add");
        if (exitCode != 0) throw new InvalidOperationException($"No user could be created: {output}");
    }

    public void Dispose() => Net($"user {Name} /delete");

    private static (int ExitCode, string Output) Net(string arguments)
    {
        using var process = Process.Start(new ProcessStartInfo("net.exe", arguments) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false })!;
        string output = process.StandardOutput.ReadToEnd() + process.StandardError.ReadToEnd();
        process.WaitForExit();
        return (process.ExitCode, output.Trim());
    }
}
