using FluentTaskScheduler.Shell;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;

namespace FluentTaskScheduler.Controls;

/// <summary>
/// The progress ring of something that runs. It is only there while it is active and its window is
/// on screen: WinUI goes on animating a ring in a window that is hidden in the notification area,
/// and the app would draw without end for as long as a task runs, which can be for days.
/// </summary>
public sealed partial class RunningRing : Grid
{
    public static readonly DependencyProperty IsActiveProperty = DependencyProperty.Register(
        nameof(IsActive), typeof(bool), typeof(RunningRing), new PropertyMetadata(false, (d, _) => ((RunningRing)d).Show()));

    private ShellPage? _shell;

    public RunningRing()
    {
        Loaded += (_, _) =>
        {
            if (_shell is null && XamlRoot.Content is ShellPage shell)
            {
                _shell = shell;
                shell.IsOnScreenChanged += Shell_IsOnScreenChanged;
            }
            Show();
        };
        Unloaded += (_, _) =>
        {
            // This can come late, when the ring is on a page again.
            if (IsLoaded || _shell is null) return;
            _shell.IsOnScreenChanged -= Shell_IsOnScreenChanged;
            _shell = null;
        };
    }

    public bool IsActive
    {
        get => (bool)GetValue(IsActiveProperty);
        set => SetValue(IsActiveProperty, value);
    }

    private void Shell_IsOnScreenChanged(object? sender, EventArgs e) => Show();

    private void Show()
    {
        bool shows = IsActive && _shell is not { IsOnScreen: false };
        if (shows == Children.Count > 0) return;

        // A ring that is switched off is only transparent. What ends its animation for certain is to take it off the page.
        if (!shows)
        {
            Children.Clear();
            return;
        }
        var ring = new ProgressRing { Width = Width, Height = Height };
        // For the eye: what a screen reader reads out next to it says that something runs.
        AutomationProperties.SetAccessibilityView(ring, AccessibilityView.Raw);
        Children.Add(ring);
    }
}
