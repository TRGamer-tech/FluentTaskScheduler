using FluentTaskScheduler.NotificationArea;
using FluentTaskScheduler.Tests.Library;
using FluentTaskScheduler.Tests.Support;

namespace FluentTaskScheduler.Tests.NotificationArea;

/// <summary>Which image of an icon file the notification area icon of a given size is drawn from.</summary>
public class IconFileTests
{
    /// <summary>
    /// The sizes of a small icon at the display scalings most displays are set to: 100, 125, 150
    /// and 200 %. At each of them the notification area shows what was drawn for that size.
    /// </summary>
    [Theory]
    [InlineData(16)]
    [InlineData(20)]
    [InlineData(24)]
    [InlineData(32)]
    public void TheAppsIcon_HasAnImageOfItsOwn_ForTheCommonDisplayScalings(int size)
    {
        IReadOnlyList<int> widths = IconFile.Widths(RepoFiles.AppIcon);

        Assert.Contains(size, widths);
        Assert.Equal(size, IconFile.WidthFor(widths, size));
    }

    [Theory]
    [InlineData(16, 16)]
    [InlineData(28, 32)] // 175 %, where the nearest image would be the one of 24 as much as that of 32
    [InlineData(36, 40)] // 225 %
    [InlineData(56, 64)] // 350 %
    [InlineData(65, 256)]
    public void ForASizeTheFileHasNoImageOf_TheNextLargerOneIsChosen(int size, int expected)
    {
        Assert.Equal(expected, IconFile.WidthFor([256, 16, 20, 24, 32, 40, 48, 64], size));
    }

    [Fact]
    public void ForASizeBeyondTheLargestImage_TheLargestIsChosen()
    {
        Assert.Equal(48, IconFile.WidthFor([16, 32, 48], 64));
    }

    /// <summary>One byte holds the width of an image, so the file writes 256 as 0.</summary>
    [Fact]
    public void TheWidths_AreReadFromTheEntriesOfTheFile_Where0StandsFor256()
    {
        using var folder = new TempFolder();
        string file = folder.File("two-images.ico");
        byte[] header = [0, 0, 1, 0, 2, 0];
        byte[] small = [48, 48, 0, 0, 1, 0, 32, 0, 0, 0, 0, 0, 0, 0, 0, 0];
        byte[] large = [0, 0, 0, 0, 1, 0, 32, 0, 0, 0, 0, 0, 0, 0, 0, 0];
        File.WriteAllBytes(file, [.. header, .. small, .. large]);

        Assert.Equal([48, 256], IconFile.Widths(file));
    }
}
