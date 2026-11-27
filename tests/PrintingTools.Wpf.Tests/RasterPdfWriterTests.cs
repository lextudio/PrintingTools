using System.IO.Compression;
using System.Text;
using PrintingTools.Wpf;
using Xunit;

namespace PrintingTools.Wpf.Tests;

public class RasterPdfWriterTests
{
    private static byte[] Solid(int w, int h, byte b, byte g, byte r, byte a)
    {
        var px = new byte[w * h * 4];
        for (var i = 0; i < px.Length; i += 4)
        {
            px[i] = b;
            px[i + 1] = g;
            px[i + 2] = r;
            px[i + 3] = a;
        }

        return px;
    }

    [Fact]
    public void WritesOnePageObjectPerPageWithAConsistentXref()
    {
        var writer = new RasterPdfWriter();
        writer.AddPage(595.5, 842, 4, 4, Solid(4, 4, 0, 0, 255, 255));
        writer.AddPage(100, 100, 2, 2, Solid(2, 2, 255, 0, 0, 255));
        var pdf = writer.ToArray();
        var text = Encoding.Latin1.GetString(pdf);

        Assert.StartsWith("%PDF-1.4", text);
        Assert.Contains("/Count 2", text);
        Assert.Contains("/MediaBox [0 0 595.5 842]", text);
        Assert.EndsWith("%%EOF\n", text);

        // Every xref offset must point at "<n> 0 obj".
        var xref = text.IndexOf("xref\n", StringComparison.Ordinal);
        var lines = text[xref..].Split('\n');
        var count = int.Parse(lines[1].Split(' ')[1]);
        for (var n = 1; n < count; n++)
        {
            var offset = int.Parse(lines[2 + n].Split(' ')[0]);
            Assert.StartsWith($"{n} 0 obj", text[offset..]);
        }

        var startxref = int.Parse(text[(text.IndexOf("startxref\n", StringComparison.Ordinal) + 10)..].Split('\n')[0]);
        Assert.Equal(xref, startxref);
    }

    [Theory]
    [InlineData(0, 0, 255, 255, 255, 0, 0)] // opaque red (BGRA 0,0,255,255) stays red
    [InlineData(0, 0, 0, 0, 255, 255, 255)] // fully transparent edge pixel becomes white, not black
    [InlineData(0, 0, 128, 128, 255, 127, 127)] // premultiplied half-covered red over white
    public void PixelsAreCompositedOverWhite(byte b, byte g, byte r, byte a, byte expectedR, byte expectedG, byte expectedB)
    {
        var writer = new RasterPdfWriter();
        writer.AddPage(10, 10, 1, 1, new[] { b, g, r, a });
        var pdf = writer.ToArray();

        var marker = Encoding.Latin1.GetBytes(">>\nstream\n");
        var content = IndexOf(pdf, marker, 0);
        var image = IndexOf(pdf, marker, content + 1); // second stream is the image
        var start = image + marker.Length;
        var end = IndexOf(pdf, Encoding.Latin1.GetBytes("\nendstream"), start);
        using var z = new ZLibStream(new MemoryStream(pdf, start, end - start), CompressionMode.Decompress);
        var rgb = new byte[3];
        Assert.Equal(3, z.Read(rgb, 0, 3));

        Assert.Equal(new[] { expectedR, expectedG, expectedB }, rgb);
    }

    private static int IndexOf(byte[] data, byte[] pattern, int from)
    {
        for (var i = from; i <= data.Length - pattern.Length; i++)
        {
            if (data.AsSpan(i, pattern.Length).SequenceEqual(pattern))
            {
                return i;
            }
        }

        return -1;
    }
}
