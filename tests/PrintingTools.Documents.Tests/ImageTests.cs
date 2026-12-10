using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using Xunit;

namespace PrintingTools.Documents.Tests;

public class ImageTests
{
    internal static byte[] Png(byte depth, byte colorType, byte[] filteredRows, int width, int height, byte interlace = 0, params (string Type, byte[] Data)[] extra)
    {
        using var output = new MemoryStream();
        output.Write(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A });
        void Chunk(string type, byte[] data)
        {
            var length = new byte[4];
            BinaryPrimitives.WriteInt32BigEndian(length, data.Length);
            output.Write(length);
            output.Write(Encoding.ASCII.GetBytes(type));
            output.Write(data);
            output.Write(new byte[4]); // the reader does not check CRCs
        }

        var header = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(header, width);
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(4), height);
        (header[8], header[9], header[12]) = (depth, colorType, interlace);
        Chunk("IHDR", header);
        foreach (var (type, data) in extra)
        {
            Chunk(type, data);
        }

        using var compressed = new MemoryStream();
        using (var zlib = new ZLibStream(compressed, CompressionLevel.Fastest, leaveOpen: true))
        {
            zlib.Write(filteredRows);
        }

        Chunk("IDAT", compressed.ToArray());
        Chunk("IEND", Array.Empty<byte>());
        return output.ToArray();
    }

    [Fact]
    public void DecodesEveryRowFilter()
    {
        // 2x5 grey; each row applies one filter to reach the same pixels 10, 30.
        byte[] rows = { 0, 10, 30, 1, 10, 20, 2, 0, 0, 3, 5, 10, 4, 0, 0 };
        var (rgb, alpha) = DocumentImage.FromBytes(Png(8, 0, rows, 2, 5)).DecodePng();
        Assert.Null(alpha);
        Assert.Equal(Enumerable.Repeat(new byte[] { 10, 10, 10, 30, 30, 30 }, 5).SelectMany(b => b), rgb);
    }

    [Fact]
    public void DecodesPaletteTransparencyPackedAndDeepSamples()
    {
        // 1-bit palette: pixels 1,0,1
        var (rgb, alpha) = DocumentImage.FromBytes(Png(1, 3, new byte[] { 0, 0b1010_0000 }, 3, 1, 0, ("PLTE", new byte[] { 1, 2, 3, 4, 5, 6 }), ("tRNS", new byte[] { 0 }))).DecodePng();
        Assert.Equal(new byte[] { 4, 5, 6, 1, 2, 3, 4, 5, 6 }, rgb);
        Assert.Equal(new byte[] { 255, 0, 255 }, alpha);

        // 16-bit RGBA
        (rgb, alpha) = DocumentImage.FromBytes(Png(16, 6, new byte[] { 0, 255, 255, 0, 0, 128, 0, 127, 255 }, 1, 1)).DecodePng();
        Assert.Equal(new byte[] { 255, 0, 127 }, rgb);
        Assert.Equal(new byte[] { 127 }, alpha);
    }

    [Fact]
    public void RefusesInterlacedDamagedAndUnknownImages()
    {
        Assert.Throws<NotSupportedException>(() => DocumentImage.FromBytes(Png(8, 0, new byte[] { 0, 0 }, 1, 1, interlace: 1)));
        Assert.Throws<NotSupportedException>(() => DocumentImage.FromBytes("GIF89a"u8.ToArray()));
        Assert.Throws<InvalidDataException>(() => DocumentImage.FromBytes(Png(8, 0, new byte[] { 0 }, 4, 4)).DecodePng());
        Assert.Throws<InvalidDataException>(() => DocumentImage.FromBytes(new byte[] { 0xFF, 0xD8, 0xFF, 0xD9 }));
    }

    [Fact]
    public void RefusesSizesTheDataCannotHold()
    {
        Assert.Throws<InvalidDataException>(() => DocumentImage.FromBytes(Png(8, 2, new byte[] { 0 }, int.MaxValue, int.MaxValue)));
        Assert.Throws<InvalidDataException>(() => DocumentImage.FromBytes(Png(8, 2, new byte[] { 0 }, 40000, 40000)));

        // Small enough to decode in principle, but the file has only a few bytes of pixels.
        var image = DocumentImage.FromBytes(Png(16, 6, new byte[] { 0 }, 20000, 20000));
        Assert.Throws<InvalidDataException>(() => image.DecodePng());

        // Data that compresses as well as Deflate allows still decodes.
        Assert.Null(DocumentImage.FromBytes(Png(8, 0, Enumerable.Repeat(new byte[] { 0 }.Concat(Enumerable.Repeat((byte)255, 2000)).ToArray(), 2000).SelectMany(r => r).ToArray(), 2000, 2000)).DecodePng().Alpha);
    }

    [Fact]
    public void DamagedImagesFailOnlyWithTheDocumentedExceptions()
    {
        var png = Png(2, 3, new byte[] { 0, 0b0001_1000, 1, 0b0100_0000 }, 3, 2, 0, ("PLTE", new byte[9]), ("tRNS", new byte[] { 0 }));
        foreach (var damaged in Damage.Variants(png))
        {
            Damage.AssertDocumented(() =>
            {
                var image = DocumentImage.FromBytes(damaged);
                image.ReadResolution();
                image.DecodePng();
            });
        }
    }

    [Fact]
    public void ReadsJpegSizeChannelsAndResolution()
    {
        byte[] jpeg =
        {
            0xFF, 0xD8,
            0xFF, 0xE0, 0, 16, (byte)'J', (byte)'F', (byte)'I', (byte)'F', 0, 1, 1, 1, 0, 144, 0, 72, 0, 0,
            0xFF, 0xC0, 0, 17, 8, 0, 20, 0, 30, 3, 1, 0x11, 0, 2, 0x11, 0, 3, 0x11, 0,
            0xFF, 0xD9,
        };
        var image = DocumentImage.FromBytes(jpeg);
        Assert.Equal((30, 20, 3, true), (image.PixelWidth, image.PixelHeight, image.Components, image.IsJpeg));
        Assert.Equal((144, 72), image.ReadResolution());
    }
}
