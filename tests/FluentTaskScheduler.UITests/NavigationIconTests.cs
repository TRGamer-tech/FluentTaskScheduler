using System.Drawing;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Capturing;

namespace FluentTaskScheduler.UITests;

/// <summary>The icons of the navigation pane, looked at on the screen: one that cannot be loaded leaves its place empty and says nothing.</summary>
public sealed class NavigationIconTests
{
    [Theory]
    [InlineData("Light")]
    [InlineData("Dark")]
    public void TheEntriesOfThePane_HaveColoredIcons(string theme)
    {
        using var app = AppSession.Launch("icons-" + theme.ToLowerInvariant(), AppSession.FirstRunDone(("Theme", theme)));
        AutomationElement settings = app.Require("NavSettings");
        app.Snapshot("pane");

        // Gray by design, so it only has to stand out from what is behind it.
        Assert.True(Eventually(settings, Contrasts), "The entry for the settings has no icon.");
        foreach (string entry in new[] { "NavAdd", "NavDashboard", "NavQuickActions", "NavScriptLibrary", "NavScriptEditor" })
            Assert.True(Eventually(app.Require(entry), IsColored), $"{entry} has no colored icon.");
    }

    private static bool Eventually(AutomationElement entry, Func<Color, Color, bool> belongsToIcon) => AppSession.Eventually(() =>
    {
        using CaptureImage picture = Capture.Element(entry);
        Bitmap pixels = picture.Bitmap;
        // The icon is in a square at the left end of the entry.
        Color background = pixels.GetPixel(pixels.Height / 2, 5);
        int count = 0;
        for (int x = 6; x < pixels.Height + 6; x++)
            for (int y = 5; y < pixels.Height - 5; y++)
                if (belongsToIcon(pixels.GetPixel(x, y), background)) count++;
        return count >= 40;
    });

    private static bool Contrasts(Color pixel, Color background) => Math.Abs(pixel.R - background.R) + Math.Abs(pixel.G - background.G) + Math.Abs(pixel.B - background.B) > 90;

    private static bool IsColored(Color pixel, Color background) =>
        Math.Max(pixel.R, Math.Max(pixel.G, pixel.B)) - Math.Min(pixel.R, Math.Min(pixel.G, pixel.B)) > 60;
}
