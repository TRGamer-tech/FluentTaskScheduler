namespace FluentTaskScheduler.NotificationArea;

/// <summary>
/// An icon file holds images of several sizes, the small ones drawn for their size rather than
/// scaled. This tells which of them to take for an icon of a given size.
/// </summary>
internal static class IconFile
{
    /// <summary>The widths in pixels of the images in <paramref name="iconFile"/>, in the order of the file.</summary>
    public static IReadOnlyList<int> Widths(string iconFile)
    {
        using var reader = new BinaryReader(File.OpenRead(iconFile));
        reader.ReadUInt16(); // reserved
        reader.ReadUInt16(); // 1 for an icon
        int count = reader.ReadUInt16();

        var widths = new int[count];
        for (int i = 0; i < count; i++)
        {
            // An entry is 16 bytes and begins with the width, where 0 stands for 256.
            byte width = reader.ReadByte();
            reader.BaseStream.Seek(15, SeekOrigin.Current);
            widths[i] = width == 0 ? 256 : width;
        }
        return widths;
    }

    /// <summary>
    /// The width of the image to draw an icon of <paramref name="size"/> from: the one of that
    /// size, else the next larger one, else the largest there is. Made smaller, an image stays
    /// sharp; made larger, it blurs, which is why Windows chooses this way as well. System.Drawing
    /// takes the nearest, which can be a smaller one.
    /// </summary>
    public static int WidthFor(IReadOnlyCollection<int> widths, int size) =>
        widths.Where(width => width >= size).DefaultIfEmpty(widths.Max()).Min();
}
