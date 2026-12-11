using System.Buffers.Binary;
using System.Drawing;

namespace FluentTaskScheduler.NotificationArea;

/// <summary>
/// An icon file holds images of several sizes, the small ones drawn for their size rather than
/// scaled. This tells which of them to take for an icon of a given size, and hands it out.
/// </summary>
/// <remarks>
/// A file that is not an icon, or not a whole one, is refused with an <see cref="ArgumentException"/>,
/// as System.Drawing refuses it.
/// </remarks>
internal static class IconFile
{
    // The file begins with 6 bytes: 0, 1 for an icon, and the number of images. Then comes an
    // entry of 16 bytes for each image: its width, where 0 stands for 256, at 0, its bits per
    // pixel at 6, the length of its data at 8 and where the data begins at 12.
    private const int HeaderSize = 6, EntrySize = 16;

    private readonly record struct Entry(int Width, int BitsPerPixel, int At, int DataAt, int DataLength);

    /// <summary>The widths in pixels of the images in <paramref name="iconFile"/>, in the order of the file.</summary>
    public static IReadOnlyList<int> Widths(string iconFile) => Entries(File.ReadAllBytes(iconFile)).Select(entry => entry.Width).ToList();

    /// <summary>
    /// The width of the image to draw an icon of <paramref name="size"/> from: the one of that
    /// size, else the next larger one, else the largest there is. Made smaller, an image stays
    /// sharp; made larger, it blurs, which is why Windows chooses this way as well. System.Drawing
    /// takes the nearest, which can be a smaller one.
    /// </summary>
    public static int WidthFor(IReadOnlyCollection<int> widths, int size) =>
        widths.Where(width => width >= size).DefaultIfEmpty(widths.Max()).Min();

    /// <summary>
    /// The image of <paramref name="iconFile"/> to draw an icon of <paramref name="size"/> from,
    /// as <see cref="WidthFor"/> chooses it, as an icon of that one image.
    /// </summary>
    /// <remarks>
    /// System.Drawing chooses among the images of a file by the width an entry gives in a single
    /// byte, where 256 is written as 0: asked for 256 pixels, it takes the image of 128 if the file
    /// has one. An icon of one image leaves it nothing to choose.
    /// </remarks>
    public static Icon ImageFor(string iconFile, int size)
    {
        byte[] file = File.ReadAllBytes(iconFile);
        List<Entry> entries = Entries(file);
        int width = WidthFor(entries.Select(entry => entry.Width).ToList(), size);
        Entry chosen = entries.Where(entry => entry.Width == width).MaxBy(entry => entry.BitsPerPixel);

        var single = new byte[HeaderSize + EntrySize + chosen.DataLength];
        file.AsSpan(0, HeaderSize).CopyTo(single);
        BinaryPrimitives.WriteUInt16LittleEndian(single.AsSpan(4), 1);
        file.AsSpan(chosen.At, EntrySize).CopyTo(single.AsSpan(HeaderSize));
        BinaryPrimitives.WriteInt32LittleEndian(single.AsSpan(HeaderSize + 12), HeaderSize + EntrySize);
        file.AsSpan(chosen.DataAt, chosen.DataLength).CopyTo(single.AsSpan(HeaderSize + EntrySize));

        using var stream = new MemoryStream(single);
        return new Icon(stream);
    }

    private static List<Entry> Entries(byte[] file)
    {
        if (file.Length < HeaderSize || ReadUInt16(file, 0) != 0 || ReadUInt16(file, 2) != 1)
            throw new ArgumentException("The file is not an icon.");

        int count = ReadUInt16(file, 4);
        if (count == 0 || file.Length < HeaderSize + count * EntrySize)
            throw new ArgumentException($"The icon file has no images, or fewer entries than the {count} it names.");

        var entries = new List<Entry>(count);
        for (int index = 0; index < count; index++)
        {
            int at = HeaderSize + index * EntrySize;
            uint length = BinaryPrimitives.ReadUInt32LittleEndian(file.AsSpan(at + 8));
            uint dataAt = BinaryPrimitives.ReadUInt32LittleEndian(file.AsSpan(at + 12));
            if (dataAt > file.Length || length > file.Length - dataAt)
                throw new ArgumentException($"Image {index + 1} of the icon file reaches beyond the end of the file.");

            byte width = file[at];
            entries.Add(new Entry(width == 0 ? 256 : width, ReadUInt16(file, at + 6), at, (int)dataAt, (int)length));
        }
        return entries;
    }

    private static int ReadUInt16(byte[] file, int at) => BinaryPrimitives.ReadUInt16LittleEndian(file.AsSpan(at));
}
