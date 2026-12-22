using FluentTaskScheduler.ViewModels;

namespace FluentTaskScheduler.Tests.ViewModels;

public class UiThreadTests
{
    /// <summary>Behaves like WinUI's: what is posted waits for the thread, and once the thread has ended a post throws.</summary>
    private sealed class WinUiContext : SynchronizationContext
    {
        private readonly Queue<Action> _posted = new();

        public bool HasEnded { get; set; }

        public override void Post(SendOrPostCallback d, object? state)
        {
            if (HasEnded) throw new InvalidOperationException("Failed to enqueue callback on DispatcherQueue.");
            _posted.Enqueue(() => d(state));
        }

        public void RunPosted()
        {
            while (_posted.TryDequeue(out Action? action)) action();
        }
    }

    private readonly WinUiContext _winUi = new();

    private UiThread NewUiThread()
    {
        SynchronizationContext? previous = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(new UiThreadContext(_winUi));
        try
        {
            return new UiThread();
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previous);
        }
    }

    [Fact]
    public void WhatIsPosted_RunsOnceTheUiThreadGetsToIt()
    {
        UiThread ui = NewUiThread();
        int runs = 0;

        ui.Post(() => runs++);
        Assert.Equal(0, runs);

        _winUi.RunPosted();
        Assert.Equal(1, runs);
    }

    [Fact]
    public void AReportToAUiThreadThatHasEnded_IsDropped_InsteadOfCrashingTheClosingApp()
    {
        UiThread ui = NewUiThread();
        _winUi.HasEnded = true;

        ui.Post(() => Assert.Fail("Nothing can run on a thread that has ended."));
    }

    [Fact]
    public void WhatFailsOnTheUiThread_IsNotSwallowed()
    {
        UiThread ui = NewUiThread();
        ui.Post(() => throw new InvalidOperationException("A mistake in the app"));

        Assert.Throws<InvalidOperationException>(_winUi.RunPosted);
    }
}
