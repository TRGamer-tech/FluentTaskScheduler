using System.Drawing;
using System.Drawing.Imaging;
using FluentTaskScheduler.NotificationArea;
using FluentTaskScheduler.Tests.Library;
using FluentTaskScheduler.Tests.Support;

namespace FluentTaskScheduler.Tests.NotificationArea;

/// <summary>The notification area icon as drawn, pixel by pixel, from the app's own icon. Windows only.</summary>
public class TrayIconImageTests
{
    private const string SkipReason = "draws with GDI+, which only Windows has";

    [SkippableTheory]
    [InlineData(96u, 16)]
    [InlineData(120u, 20)]
    [InlineData(144u, 24)]
    [InlineData(192u, 32)]
    public void TheIcon_HasTheSizeOfASmallIcon_AtEachDisplayScaling(uint dpi, int size)
    {
        Skip.IfNot(OperatingSystem.IsWindows(), "asks Windows");

        Assert.Equal(size, TrayIconImage.SizeAt(dpi));
    }

    [SkippableFact]
    public void ADigit_IsDrawnNinePixelsHigh_OnTheSmallestIcon()
    {
        Skip.IfNot(OperatingSystem.IsWindows(), SkipReason);
        CountBadge badge = TrayIconLayout.CountBadge(16, "7", besidePauseSign: false);

        using Bitmap image = TrayIconImage.Draw(RepoFiles.AppIcon, 16, runningTasks: 7, snoozed: false);

        List<int> inkedRows = Enumerable.Range(badge.Area.Top, badge.Area.Height)
            .Where(y => Enumerable.Range(badge.Text.Left, badge.Text.Width).Any(x => IsWhite(image.GetPixel(x, y))))
            .ToList();
        Assert.NotEmpty(inkedRows);
        Assert.Equal((badge.Text.Top, badge.Text.Top + 8), (inkedRows.Min(), inkedRows.Max()));
    }

    /// <summary>The icon file has images of these sizes, the smallest drawn for theirs: nothing may scale or blend them.</summary>
    [SkippableTheory]
    [InlineData(16)]
    [InlineData(20)]
    [InlineData(24)]
    [InlineData(32)]
    public void AnImageTheFileHasOfTheSizeAskedFor_IsShownAsItIs_PixelForPixel(int size)
    {
        Skip.IfNot(OperatingSystem.IsWindows(), SkipReason);
        using var icon = new Icon(RepoFiles.AppIcon, size, size);
        using Bitmap ofTheFile = icon.ToBitmap();
        Assert.Equal(new Size(size, size), ofTheFile.Size);

        using Bitmap image = TrayIconImage.Draw(RepoFiles.AppIcon, size, runningTasks: 0, snoozed: false);

        Assert.Equal(new Size(size, size), image.Size);
        Assert.All(Pixels(new Rectangle(0, 0, size, size)), point => Assert.Equal(ofTheFile.GetPixel(point.X, point.Y).ToArgb(), image.GetPixel(point.X, point.Y).ToArgb()));
    }

    /// <summary>
    /// An icon of three images, each of one colour, tells from the colour of what is drawn which
    /// image it was drawn from. 28 pixels is the small icon at a scaling of 175 %: the image of 32
    /// is made smaller rather than the equally near one of 24 enlarged, which System.Drawing would
    /// take for coming first in the file. 64 has to come from the image of 256, which
    /// System.Drawing would pass over for the one of 32.
    /// </summary>
    [SkippableTheory]
    [InlineData(24, 24)]
    [InlineData(28, 32)]
    [InlineData(64, 256)]
    public void TheIcon_IsDrawnFromTheImageOfItsSize_ElseFromTheNextLargerOne(int size, int drawnFrom)
    {
        Skip.IfNot(OperatingSystem.IsWindows(), SkipReason);
        var colours = new Dictionary<int, Color>
        {
            [24] = Color.FromArgb(200, 40, 40),
            [32] = Color.FromArgb(40, 40, 200),
            [256] = Color.FromArgb(40, 160, 40)
        };
        using var folder = new TempFolder();
        string file = folder.File("three-colours.ico");
        File.WriteAllBytes(file, IconOfOneColourEach(colours));

        using Bitmap image = TrayIconImage.Draw(file, size, runningTasks: 0, snoozed: false);

        Color expected = colours[drawnFrom];
        Assert.Equal(new Size(size, size), image.Size);
        Assert.All(Pixels(new Rectangle(0, 0, size, size)), point =>
        {
            Color pixel = image.GetPixel(point.X, point.Y);
            Assert.True(Math.Abs(pixel.R - expected.R) <= 3 && Math.Abs(pixel.G - expected.G) <= 3 && Math.Abs(pixel.B - expected.B) <= 3 && pixel.A >= 252,
                $"The pixel at {point} is {pixel}, where the image of {drawnFrom} pixels is {expected}.");
        });
    }

    [SkippableTheory]
    [InlineData(16)]
    [InlineData(20)]
    [InlineData(24)]
    [InlineData(32)]
    public void TheMarks_ChangeNothingOutsideTheirPlaces(int size)
    {
        Skip.IfNot(OperatingSystem.IsWindows(), SkipReason);
        Rectangle pauseSign = TrayIconLayout.PauseSign(size).Disc;
        Rectangle badge = TrayIconLayout.CountBadge(size, "9+", besidePauseSign: true).Area;

        using Bitmap plain = TrayIconImage.Draw(RepoFiles.AppIcon, size, runningTasks: 0, snoozed: false);
        using Bitmap marked = TrayIconImage.Draw(RepoFiles.AppIcon, size, runningTasks: 12, snoozed: true);

        List<Point> changed = (from x in Enumerable.Range(0, size)
                               from y in Enumerable.Range(0, size)
                               where plain.GetPixel(x, y).ToArgb() != marked.GetPixel(x, y).ToArgb()
                               select new Point(x, y)).ToList();
        Assert.NotEmpty(changed);
        Assert.All(changed, point => Assert.True(pauseSign.Contains(point) || badge.Contains(point), $"The pixel at {point} changed."));
    }

    [SkippableTheory]
    [InlineData(16)]
    [InlineData(20)]
    [InlineData(24)]
    [InlineData(32)]
    public void ThePauseSign_HasSharpBars(int size)
    {
        Skip.IfNot(OperatingSystem.IsWindows(), SkipReason);
        PauseSign sign = TrayIconLayout.PauseSign(size);

        using Bitmap image = TrayIconImage.Draw(RepoFiles.AppIcon, size, runningTasks: 0, snoozed: true);

        // Every pixel of a bar has the bar's colour, and the pixels between the bars the disc's.
        Color bar = image.GetPixel(sign.LeftBar.X, sign.LeftBar.Y);
        Color disc = image.GetPixel(sign.LeftBar.Right, sign.Disc.Height / 2);
        Assert.All(Pixels(sign.LeftBar).Concat(Pixels(sign.RightBar)), point => Assert.Equal(bar.ToArgb(), image.GetPixel(point.X, point.Y).ToArgb()));
        Assert.All(Pixels(Rectangle.FromLTRB(sign.LeftBar.Right, sign.LeftBar.Top, sign.RightBar.Left, sign.LeftBar.Bottom)),
            point => Assert.Equal(disc.ToArgb(), image.GetPixel(point.X, point.Y).ToArgb()));
        Assert.True(bar.GetBrightness() < 0.2f && disc.GetBrightness() > 0.3f, $"The bars are {bar}, the disc {disc}.");
    }

    // Mostly covered by the white figures: the badge's red has hardly any green or blue, and the
    // badge lies over the one light part of the app's icon, the face of its clock.
    private static bool IsWhite(Color pixel) => Math.Min(pixel.R, Math.Min(pixel.G, pixel.B)) > 200;

    /// <summary>An icon file with an opaque square image of one colour for each width, the images stored as PNG, as Windows allows.</summary>
    private static byte[] IconOfOneColourEach(IReadOnlyDictionary<int, Color> colours)
    {
        List<byte[]> images = colours.Select(pair =>
        {
            using var bitmap = new Bitmap(pair.Key, pair.Key, PixelFormat.Format32bppArgb);
            using (Graphics graphics = Graphics.FromImage(bitmap)) graphics.Clear(pair.Value);
            using var png = new MemoryStream();
            bitmap.Save(png, ImageFormat.Png);
            return png.ToArray();
        }).ToList();

        using var file = new MemoryStream();
        using (var writer = new BinaryWriter(file))
        {
            writer.Write((ushort)0);
            writer.Write((ushort)1);
            writer.Write((ushort)colours.Count);
            int dataAt = 6 + 16 * colours.Count;
            foreach (var (width, image) in colours.Keys.Zip(images))
            {
                byte widthByte = (byte)(width == 256 ? 0 : width);
                writer.Write(widthByte);        // width
                writer.Write(widthByte);        // height
                writer.Write((byte)0);          // colours of a palette: none
                writer.Write((byte)0);
                writer.Write((ushort)1);        // planes
                writer.Write((ushort)32);       // bits per pixel
                writer.Write(image.Length);
                writer.Write(dataAt);
                dataAt += image.Length;
            }
            foreach (byte[] image in images) writer.Write(image);
        }
        return file.ToArray();
    }

    private static IEnumerable<Point> Pixels(Rectangle area) =>
        from x in Enumerable.Range(area.Left, area.Width)
        from y in Enumerable.Range(area.Top, area.Height)
        select new Point(x, y);
}
