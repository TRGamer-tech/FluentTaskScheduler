using System.Diagnostics;
using System.Drawing;
using Axe.Windows.Automation;
using Axe.Windows.Automation.Data;
using FlaUI.Core.Definitions;
using FlaUI.Core.Input;
using FlaUI.Core.Patterns;

namespace FluentTaskScheduler.UITests;

/// <summary>
/// Checks the app's window against the accessibility rules of Axe.Windows, the engine of
/// Accessibility Insights for Windows: that what a screen reader lands on has a name, a control
/// type that fits and the patterns the type promises, that names are not repeated among
/// neighbours, and more. A scan reads every element of the window through UI Automation, across
/// to the app's process, and so takes a second or more.
/// </summary>
/// <remarks>
/// The first scan makes the test process DPI aware, as UI Automation asks of its clients and the
/// library does unless told otherwise. On a display at 100 %, which the build machines have,
/// nothing changes by that.
/// </remarks>
internal static class AccessibilityScan
{
    private const string RulesPage = "https://github.com/microsoft/axe-windows/blob/main/docs/RulesDescription.md";

    // More than any page or dialog of the app has.
    private const int MostScreenfuls = 20;

    /// <summary>
    /// Scans the window as it is and returns what breaks a rule in <paramref name="part"/> of it,
    /// and is found again by a second scan when the first found anything. Each scan leaves a file
    /// in the artifacts folder for Accessibility Insights for Windows to open, <paramref name="name"/>.a11ytest
    /// and <paramref name="name"/>-again.a11ytest: every element, what was found on it, and a picture of the window.
    /// </summary>
    public static List<AccessibilityViolation> Scan(this AppSession app, WindowPart part, string name)
    {
        // Wherever the last click left the pointer, a tool tip may be showing, and would be scanned
        // with the window. Over the strip that moves the window there is none.
        Rectangle window = app.Window.BoundingRectangle;
        Mouse.Position = new Point(window.Left + window.Width / 2, window.Top + 12);
        Thread.Sleep(300); // what has just opened or scrolled is still moving into place

        List<AccessibilityViolation> found = ScanOnce(app, part, name);
        if (found.Count == 0) return found;

        // A list that changes while the scan reads it, as the dashboard's upcoming tasks do when one
        // of Windows' own tasks has run, puts rows away under its hands. A row on its way out can
        // have lost some of its properties and kept others, which looks to the rules like a row
        // without the properties a row must have. Such a finding is gone in a second scan; one that
        // is about the app is found again, on the same element.
        HashSet<string> foundAgain = ScanOnce(app, part, name + "-again").Select(violation => violation.Key).ToHashSet();
        List<AccessibilityViolation> confirmed = found.Where(violation => foundAgain.Contains(violation.Key)).ToList();
        foreach (AccessibilityViolation gone in found.Except(confirmed)) app.Log($"Not found again, so not counted: {gone}");
        if (confirmed.Count > 0) app.Snapshot(name);
        return confirmed;
    }

    private static List<AccessibilityViolation> ScanOnce(AppSession app, WindowPart part, string name)
    {
        Config config = Config.Builder.ForProcessId(app.Window.Properties.ProcessId.Value)
            .WithOutputFileFormat(OutputFileFormat.A11yTest)
            .WithOutputDirectory(app.ArtifactsDir)
            .WithAlwaysSaveTestFile()
            .Build();
        var clock = Stopwatch.StartNew();
        ScanOutput output = ScanAndScanAgainIfItBreaks(app, config, name);
        if (output.WindowScanOutputs.Count == 0) throw new InvalidOperationException("Axe.Windows found no window of the app to scan.");

        // An element that went away while the scan was reading it has no properties left, and to
        // the rules it looks as if it had neither a name nor a place. That says nothing about it.
        List<AccessibilityViolation> inTheWindow = output.WindowScanOutputs
            .SelectMany(scanned => scanned.Errors)
            .Where(error => error.Element.Properties is { Count: > 0 })
            .Select(error => new AccessibilityViolation(name, error))
            .ToList();
        List<AccessibilityViolation> found = inTheWindow.Where(violation => violation.Part == part).ToList();
        int accepted = found.RemoveAll(violation => AcceptedViolations.All.Any(entry => entry.Covers(violation)));

        app.Log($"Accessibility scan {name}: {found.Count} violation(s) in the {part.ToString().ToLowerInvariant()} " +
                $"and {accepted} accepted, of {inTheWindow.Count} in the whole window, in {clock.ElapsedMilliseconds} ms");
        return found;
    }

    /// <summary>
    /// Axe.Windows reads the properties of the elements in parallel, and an element that goes away
    /// in the middle can make it fail from inside: on the ARM64 build machine a NullReferenceException
    /// came out of its tree walk while the script editor's output was still scrolling to its last
    /// line. Such a scan is made again, a moment later; one that fails three times fails the test.
    /// </summary>
    private static ScanOutput ScanAndScanAgainIfItBreaks(AppSession app, Config config, string name)
    {
        for (int attempt = 1; ; attempt++)
        {
            try
            {
                return ScannerFactory.CreateScanner(config).Scan(new ScanOptions(scanId: name));
            }
            catch (Exception ex) when (attempt < 3 && ex is AggregateException or NullReferenceException or AxeWindowsAutomationException)
            {
                app.Log($"Accessibility scan {name} broke inside Axe.Windows and is made again: {ex.GetBaseException().GetType().Name}: {ex.GetBaseException().Message}");
                Thread.Sleep(500);
            }
        }
    }

    /// <summary>
    /// Scans the window once for every screenful of what the element with the automation id
    /// <paramref name="scrollerId"/> scrolls, from its top to its end. WinUI gives an element that
    /// is scrolled out of view no place on the screen, and most rules pass over an element
    /// without one: a single scan would only judge what shows first.
    /// </summary>
    public static List<AccessibilityViolation> ScanPageByPage(this AppSession app, WindowPart part, string name, string scrollerId)
    {
        IScrollPattern scroll = app.Require(scrollerId).Patterns.Scroll.Pattern;
        if (scroll.VerticallyScrollable.Value) scroll.SetScrollPercent(ScrollPatternConstants.NoScroll, 0);

        var found = new Dictionary<string, AccessibilityViolation>();
        for (int screenful = 1; ; screenful++)
        {
            WaitUntilStill(scroll);

            foreach (AccessibilityViolation violation in app.ScanScreenful(part, $"{name}-{screenful}", scrollerId, scroll)) found.TryAdd(violation.Key, violation);

            if (!scroll.VerticallyScrollable.Value || scroll.VerticalScrollPercent.Value >= 99.9) return found.Values.ToList();
            if (screenful == MostScreenfuls) throw new InvalidOperationException($"'{scrollerId}' has not come to its end after {MostScreenfuls} screenfuls.");
            scroll.Scroll(ScrollAmount.NoAmount, ScrollAmount.LargeIncrement);
        }
    }

    /// <summary>
    /// Scans one screenful. An element across the edge of what the scroller shows has only the place
    /// of the part that shows, on this screenful and on the next, and three pixels of a bullet look to
    /// the rules like an element that is too small. So what is found on such an element is no verdict
    /// yet: the scroller moves on by a quarter of its height, the element is whole, and what a scan
    /// finds then counts.
    /// </summary>
    private static List<AccessibilityViolation> ScanScreenful(this AppSession app, WindowPart part, string name, string scrollerId, IScrollPattern scroll)
    {
        List<AccessibilityViolation> found = app.Scan(part, name);
        if (found.Count == 0 || !scroll.VerticallyScrollable.Value) return found;

        Rectangle view = app.Require(scrollerId).BoundingRectangle;
        double here = scroll.VerticalScrollPercent.Value;
        ScrollEdge EdgeOf(AccessibilityViolation violation, double percent) =>
            violation.IsInside(scrollerId) && violation.Place is { } place ? EdgeAcross(place, view, percent) : ScrollEdge.None;

        List<AccessibilityViolation> counted = found.Where(violation => EdgeOf(violation, here) == ScrollEdge.None).ToList();
        foreach (IGrouping<ScrollEdge, AccessibilityViolation> cutOff in found.Except(counted).GroupBy(violation => EdgeOf(violation, here)).ToList())
        {
            // The scroll percentage is one of the way there is to go: all of the content but one screenful.
            double seen = scroll.VerticalViewSize.Value;
            double quarter = 25 * seen / (100 - seen);
            double there = Math.Clamp(cutOff.Key == ScrollEdge.Top ? here - quarter : here + quarter, 0, 100);
            scroll.SetScrollPercent(ScrollPatternConstants.NoScroll, there);
            WaitUntilStill(scroll);

            // Other elements are across the edge now, and those are not judged here. One of the first
            // that still is does not fit in the view at all, so what was found on it stands.
            List<AccessibilityViolation> now = app.Scan(part, $"{name}-{cutOff.Key.ToString().ToLowerInvariant()}");
            double arrived = scroll.VerticalScrollPercent.Value;
            HashSet<string> before = cutOff.Select(violation => violation.Key).ToHashSet();
            List<AccessibilityViolation> confirmed = now.Where(violation => before.Contains(violation.Key) || EdgeOf(violation, arrived) == ScrollEdge.None).ToList();
            counted.AddRange(confirmed);
            foreach (AccessibilityViolation gone in cutOff.Where(violation => confirmed.All(other => other.Key != violation.Key)))
                app.Log($"Only cut off at the {cutOff.Key.ToString().ToLowerInvariant()} edge of the view, so not counted: {gone}");

            scroll.SetScrollPercent(ScrollPatternConstants.NoScroll, here);
            WaitUntilStill(scroll);
        }
        return counted;
    }

    /// <summary>
    /// The edge of <paramref name="view"/> that cuts off an element of which <paramref name="place"/> shows,
    /// given how far the view is scrolled. Nothing is cut off at the top of the content or at its end.
    /// </summary>
    internal static ScrollEdge EdgeAcross(Rectangle place, Rectangle view, double scrollPercent)
    {
        // Places are rounded to whole pixels, so an edge can be one off.
        if (place.Top <= view.Top + 1 && scrollPercent > 0.1) return ScrollEdge.Top;
        if (place.Bottom >= view.Bottom - 1 && scrollPercent < 99.9) return ScrollEdge.Bottom;
        return ScrollEdge.None;
    }

    /// <summary>
    /// Fails the test if a scan of <paramref name="what"/> found anything. What it then says is a
    /// line for each violation, with the scan it is from, the rule, the element and where it is,
    /// and after those each rule in words.
    /// </summary>
    public static void AssertNothingFound(string what, IReadOnlyCollection<AccessibilityViolation> found) =>
        Assert.True(found.Count == 0, Report(what, found));

    // A scroll viewer may glide to where it was told to go. A scan made on the way would pass
    // over what had not come into view yet when the scan read it.
    private static void WaitUntilStill(IScrollPattern scroll)
    {
        for (int look = 0; look < 30; look++)
        {
            double before = scroll.VerticalScrollPercent.Value;
            Thread.Sleep(100);
            if (scroll.VerticalScrollPercent.Value.Equals(before)) return;
        }
    }

    private static string Report(string what, IReadOnlyCollection<AccessibilityViolation> found)
    {
        var lines = new List<string> { $"{what} breaks accessibility rules in {found.Count} place(s):" };
        lines.AddRange(found.Select(violation => violation.ToString()));
        lines.AddRange(found.DistinctBy(violation => violation.Rule).Select(Explain));
        lines.Add($"Each scan left a file of its name ending in .a11ytest in the artifacts, for Accessibility Insights for Windows. The rules: {RulesPage}");
        return string.Join(Environment.NewLine, lines);
    }

    private static string Explain(AccessibilityViolation violation)
    {
        string knownIssue = violation.FrameworkIssue is { } link ? $" A known shortcoming of the UI framework: {link}" : "";
        return $"{violation.Rule}: {violation.Description} How to fix: {violation.HowToFix.ReplaceLineEndings(" ")}{knownIssue}";
    }
}

/// <summary>Where a view that scrolls vertically cuts an element off.</summary>
internal enum ScrollEdge
{
    None,
    Top,
    Bottom
}
