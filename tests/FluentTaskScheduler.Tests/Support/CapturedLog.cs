using System.Collections.Concurrent;
using Serilog;
using Serilog.Core;
using Serilog.Events;

namespace FluentTaskScheduler.Tests.Support;

/// <summary>
/// What the app writes to its log until this is disposed. There is one log for the whole process and
/// tests run side by side, so a test asks for what names something of its own, such as its folder.
/// </summary>
public sealed class CapturedLog : ILogEventSink, IDisposable
{
    private readonly ConcurrentQueue<LogEvent> _events = new();
    private readonly ILogger _before = Log.Logger;

    public CapturedLog() => Log.Logger = new LoggerConfiguration().WriteTo.Sink(this).CreateLogger();

    public void Dispose() => Log.Logger = _before;

    /// <summary>The errors that name <paramref name="something"/>, in the order they were written.</summary>
    public string[] ErrorsAbout(string something) =>
        [.. _events.Where(written => written.Level == LogEventLevel.Error).Select(written => written.RenderMessage()).Where(message => message.Contains(something, StringComparison.Ordinal))];

    void ILogEventSink.Emit(LogEvent logEvent) => _events.Enqueue(logEvent);
}
