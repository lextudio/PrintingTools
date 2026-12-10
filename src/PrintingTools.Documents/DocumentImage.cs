using System.Buffers.Binary;
using System.IO.Compression;

namespace PrintingTools.Documents;

/// <summary>A PNG or JPEG image to place in a document.</summary>
public sealed class DocumentImage
{
    private static readonly byte[] PngSignature = { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A };

    private DocumentImage(byte[] data, bool isJpeg, int width, int height, int components, bool invertedCmyk)
    {
        Data = data;
        IsJpeg = isJpeg;
        PixelWidth = width;
        PixelHeight = height;
        Components = components;
        InvertedCmyk = invertedCmyk;
    }

    /// <summary>Gets the width in pixels.</summary>
    public int PixelWidth { get; }

    /// <summary>Gets the height in pixels.</summary>
    public int PixelHeight { get; }

    internal byte[] Data { get; }

    internal bool IsJpeg { get; }

    /// <summary>JPEG colour channels (1, 3 or 4).</summary>
    internal int Components { get; }

    internal bool InvertedCmyk { get; }

    /// <summary>Loads a PNG or JPEG file.</summary>
    public static DocumentImage FromFile(string path) => FromBytes(File.ReadAllBytes(path));

    /// <summary>Reads a PNG or JPEG image from memory.</summary>
    /// <exception cref="NotSupportedException">The data is another format, or an interlaced PNG.</exception>
    /// <exception cref="InvalidDataException">The header is damaged. Damaged PNG pixels are reported when the document is written.</exception>
    public static DocumentImage FromBytes(byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);
        if (data.AsSpan().StartsWith(PngSignature))
        {
            if (data.Length < 33)
            {
                throw new InvalidDataException("The PNG image is truncated.");
            }

            if (data[28] != 0)
            {
                throw new NotSupportedException("Interlaced PNG images are not supported; save the image without interlacing.");
            }

            var width = BinaryPrimitives.ReadInt32BigEndian(data.AsSpan(16));
            var height = BinaryPrimitives.ReadInt32BigEndian(data.AsSpan(20));
            if (width <= 0 || height <= 0)
            {
                throw new InvalidDataException("The PNG image has no pixels.");
            }

            return (long)width * height <= Array.MaxLength / 3
                ? new DocumentImage(data, false, width, height, 0, false)
                : throw new InvalidDataException("The PNG image declares more pixels than can be decoded.");
        }

        return data.Length > 3 && data[0] == 0xFF && data[1] == 0xD8
            ? ReadJpeg(data)
            : throw new NotSupportedException("Only PNG and JPEG images are supported.");
    }

    private static DocumentImage ReadJpeg(byte[] data)
    {
        var adobe = false;
        var position = 2;
        while (position + 9 < data.Length)
        {
            if (data[position] != 0xFF)
            {
                break;
            }

            var marker = data[position + 1];
            if (marker == 0xFF)
            {
                position++; // fill byte
                continue;
            }

            var length = (data[position + 2] << 8) | data[position + 3];
            if (marker is >= 0xC0 and <= 0xCF and not (0xC4 or 0xC8 or 0xCC))
            {
                var height = (data[position + 5] << 8) | data[position + 6];
                var width = (data[position + 7] << 8) | data[position + 8];
                int components = data[position + 9];
                if (data[position + 4] != 8 || components is not (1 or 3 or 4))
                {
                    throw new NotSupportedException("Only 8-bit grey, colour and CMYK JPEG images are supported.");
                }

                return width > 0 && height > 0
                    ? new DocumentImage(data, true, width, height, components, adobe && components == 4)
                    : throw new InvalidDataException("The JPEG image has no pixels.");
            }

            adobe |= marker == 0xEE && length >= 12 && data.AsSpan(position + 4).StartsWith("Adobe"u8);
            position += 2 + length;
        }

        throw new InvalidDataException("The JPEG image has no frame header.");
    }

    /// <summary>Gets the resolution stored in the file, or 96 dpi when there is none.</summary>
    internal (double X, double Y) ReadResolution()
    {
        (double X, double Y) resolution = (0, 0);
        if (IsJpeg)
        {
            // JFIF: the APP0 segment has to come first.
            if (Data.Length >= 18 && Data[3] == 0xE0 && Data.AsSpan(6).StartsWith("JFIF\0"u8) && Data[13] is 1 or 2)
            {
                var scale = Data[13] == 2 ? 2.54 : 1; // per centimetre or per inch
                resolution = (BinaryPrimitives.ReadUInt16BigEndian(Data.AsSpan(14)) * scale, BinaryPrimitives.ReadUInt16BigEndian(Data.AsSpan(16)) * scale);
            }
        }
        else
        {
            for (var position = 8; position + 12 <= Data.Length;)
            {
                var length = BinaryPrimitives.ReadInt32BigEndian(Data.AsSpan(position));
                var type = Data.AsSpan(position + 4, 4);
                if (length < 0 || position + 12L + length > Data.Length || type.SequenceEqual("IDAT"u8))
                {
                    break;
                }

                if (type.SequenceEqual("pHYs"u8) && length == 9 && Data[position + 16] == 1)
                {
                    resolution = (
                        BinaryPrimitives.ReadUInt32BigEndian(Data.AsSpan(position + 8)) * 0.0254,
                        BinaryPrimitives.ReadUInt32BigEndian(Data.AsSpan(position + 12)) * 0.0254);
                }

                position += 12 + length;
            }
        }

        return resolution is { X: >= 1, Y: >= 1 } ? resolution : (96, 96);
    }

    /// <summary>Decodes a PNG to 8-bit RGB and, when it is not fully opaque, an alpha plane.</summary>
    internal (byte[] Rgb, byte[]? Alpha) DecodePng()
    {
        int depth = Data[24];
        int colorType = Data[25];
        var channels = colorType switch { 0 or 3 => 1, 2 => 3, 4 => 2, 6 => 4, _ => throw new InvalidDataException("The PNG colour type is unknown.") };
        if (depth is not (1 or 2 or 4 or 8 or 16))
        {
            throw new InvalidDataException("The PNG bit depth is unknown.");
        }

        using var compressed = new MemoryStream();
        byte[] palette = Array.Empty<byte>(), transparency = Array.Empty<byte>();
        for (var position = 8; position + 12 <= Data.Length;)
        {
            var length = BinaryPrimitives.ReadInt32BigEndian(Data.AsSpan(position));
            if (length < 0 || position + 12L + length > Data.Length)
            {
                throw new InvalidDataException("The PNG image is truncated.");
            }

            var type = Data.AsSpan(position + 4, 4);
            var content = Data.AsSpan(position + 8, length);
            if (type.SequenceEqual("IDAT"u8))
            {
                compressed.Write(content);
            }
            else if (type.SequenceEqual("PLTE"u8))
            {
                palette = content.ToArray();
            }
            else if (type.SequenceEqual("tRNS"u8))
            {
                transparency = content.ToArray();
            }

            position += 12 + length;
        }

        // Deflate shrinks data at most 1032 times, so a small file that declares a huge image fails before the buffers exist.
        var rowLength = ((long)PixelWidth * channels * depth + 7) / 8;
        if (rowLength > Array.MaxLength || (rowLength + 1) * PixelHeight > compressed.Length * 1032)
        {
            throw new InvalidDataException("The PNG image is damaged: it has too little data for its size.");
        }

        var stride = (int)rowLength;
        var pixelBytes = Math.Max(1, channels * depth / 8);
        var row = new byte[stride];
        var previous = new byte[stride];
        var rgb = new byte[PixelWidth * PixelHeight * 3];
        var alpha = new byte[PixelWidth * PixelHeight];
        var opaque = true;

        compressed.Position = 0;
        using var pixels = new ZLibStream(compressed, CompressionMode.Decompress);
        Span<int> sample = stackalloc int[4];
        var maximum = (1 << depth) - 1;
        try
        {
            for (var y = 0; y < PixelHeight; y++)
            {
                var filter = pixels.ReadByte();
                pixels.ReadExactly(row);
                Unfilter(filter, row, previous, pixelBytes);
                for (var x = 0; x < PixelWidth; x++)
                {
                    for (var c = 0; c < channels; c++)
                    {
                        var index = x * channels + c;
                        sample[c] = depth switch
                        {
                            8 => row[index],
                            16 => (row[index * 2] << 8) | row[index * 2 + 1],
                            _ => (row[index * depth / 8] >> (8 - depth - index * depth % 8)) & maximum,
                        };
                    }

                    var pixel = y * PixelWidth + x;
                    var target = rgb.AsSpan(pixel * 3, 3);
                    var a = 255;
                    switch (colorType)
                    {
                        case 3:
                            palette.AsSpan(sample[0] * 3, 3).CopyTo(target);
                            a = sample[0] < transparency.Length ? transparency[sample[0]] : 255;
                            break;
                        case 0 or 4:
                            target.Fill((byte)(sample[0] * 255 / maximum));
                            a = colorType == 4 ? sample[1] * 255 / maximum
                                : transparency.Length >= 2 && sample[0] == ((transparency[0] << 8) | transparency[1]) ? 0 : 255;
                            break;
                        default:
                            for (var c = 0; c < 3; c++)
                            {
                                target[c] = (byte)(sample[c] * 255 / maximum);
                            }

                            a = colorType == 6 ? sample[3] * 255 / maximum
                                : transparency.Length >= 6
                                  && sample[0] == ((transparency[0] << 8) | transparency[1])
                                  && sample[1] == ((transparency[2] << 8) | transparency[3])
                                  && sample[2] == ((transparency[4] << 8) | transparency[5]) ? 0 : 255;
                            break;
                    }

                    alpha[pixel] = (byte)a;
                    opaque &= a == 255;
                }

                (row, previous) = (previous, row);
            }
        }
        catch (Exception ex) when (ex is EndOfStreamException or ArgumentOutOfRangeException)
        {
            throw new InvalidDataException("The PNG image is damaged.", ex);
        }

        return (rgb, opaque ? null : alpha);
    }

    private static void Unfilter(int filter, byte[] row, byte[] previous, int pixelBytes)
    {
        if (filter is < 0 or > 4)
        {
            throw new InvalidDataException("The PNG image uses an unknown row filter.");
        }

        for (var i = 0; i < row.Length && filter != 0; i++)
        {
            int left = i >= pixelBytes ? row[i - pixelBytes] : 0;
            int up = previous[i];
            int corner = i >= pixelBytes ? previous[i - pixelBytes] : 0;
            row[i] += (byte)(filter switch
            {
                1 => left,
                2 => up,
                3 => (left + up) / 2,
                _ => Paeth(left, up, corner),
            });
        }
    }

    private static int Paeth(int left, int up, int corner)
    {
        var estimate = left + up - corner;
        var (a, b, c) = (Math.Abs(estimate - left), Math.Abs(estimate - up), Math.Abs(estimate - corner));
        return a <= b && a <= c ? left : b <= c ? up : corner;
    }
}
