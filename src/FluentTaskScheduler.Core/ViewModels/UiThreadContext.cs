namespace FluentTaskScheduler.ViewModels;

/// <summary>
/// The synchronization context of the UI thread, for an app whose UI thread ends before its
/// process does. While the app closes, a timer or a finished task may still report to that thread.
/// WinUI's own context then throws in whatever thread reports, and the app crashes while it closes.
/// This one drops the report: nobody is left to see it.
/// </summary>
/// <param name="ui">The context that brings work to the UI thread.</param>
public sealed class UiThreadContext(SynchronizationContext ui) : SynchronizationContext
{
    public override void Post(SendOrPostCallback d, object? state)
    {
        try
        {
            ui.Post(d, state);
        }
        catch (InvalidOperationException)
        {
            // The UI thread has ended. The posted work itself cannot have thrown this: it runs later.
        }
    }

    public override void Send(SendOrPostCallback d, object? state) => ui.Send(d, state);

    public override SynchronizationContext CreateCopy() => new UiThreadContext(ui.CreateCopy());
}
