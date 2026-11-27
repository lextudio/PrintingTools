using System.IO.Compression;
using System.Text;

namespace PrintingTools.Wpf;

/// <summary>Minimal PDF 1.4 writer: one Flate-compressed RGB image per page, scaled to the page box.</summary>
internal sealed class RasterPdfWriter
{
    private readonly List<(double WidthPt, double HeightPt, int PxWidth, int PxHeight, byte[] Rgb)> _pages = new();

    public void AddPage(double widthPt, double heightPt, int pxWidth, int pxHeight, byte[] premultipliedBgra)
    {
        // Composite over white: with premultiplied alpha that is c + (255 - a). Edge pixels that the page rectangle
        // only partly covers (pixel sizes are rounded up) therefore become white, not dark seams.
        var rgb = new byte[pxWidth * pxHeight * 3];
        for (int i = 0, o = 0; i < pxWidth * pxHeight * 4; i += 4, o += 3)
        {
            var inverse = 255 - premultipliedBgra[i + 3];
            rgb[o] = (byte)Math.Min(255, premultipliedBgra[i + 2] + inverse);
            rgb[o + 1] = (byte)Math.Min(255, premultipliedBgra[i + 1] + inverse);
            rgb[o + 2] = (byte)Math.Min(255, premultipliedBgra[i] + inverse);
        }

        _pages.Add((widthPt, heightPt, pxWidth, pxHeight, rgb));
    }

    public byte[] ToArray()
    {
        using var ms = new MemoryStream();
        var offsets = new List<long>();

        void Write(string text) => ms.Write(Encoding.ASCII.GetBytes(text));

        void BeginObject()
        {
            offsets.Add(ms.Position);
            Write($"{offsets.Count} 0 obj\n");
        }

        Write("%PDF-1.4\n%âãÏÓ\n");

        // Object ids: 1 catalog, 2 pages, then per page: page, content, image.
        BeginObject();
        Write("<< /Type /Catalog /Pages 2 0 R >>\nendobj\n");
        BeginObject();
        var kids = string.Join(" ", Enumerable.Range(0, _pages.Count).Select(i => $"{3 + i * 3} 0 R"));
        Write($"<< /Type /Pages /Count {_pages.Count} /Kids [{kids}] >>\nendobj\n");

        for (var i = 0; i < _pages.Count; i++)
        {
            var (w, h, pxW, pxH, rgb) = _pages[i];
            var pageId = 3 + i * 3;
            BeginObject();
            Write($"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 {F(w)} {F(h)}] /Resources << /XObject << /Im0 {pageId + 2} 0 R >> >> /Contents {pageId + 1} 0 R >>\nendobj\n");

            var content = Encoding.ASCII.GetBytes($"q {F(w)} 0 0 {F(h)} 0 0 cm /Im0 Do Q\n");
            BeginObject();
            Write($"<< /Length {content.Length} >>\nstream\n");
            ms.Write(content);
            Write("endstream\nendobj\n");

            byte[] compressed;
            using (var z = new MemoryStream())
            {
                using (var deflate = new ZLibStream(z, CompressionLevel.Optimal, leaveOpen: true))
                {
                    deflate.Write(rgb);
                }

                compressed = z.ToArray();
            }

            BeginObject();
            Write($"<< /Type /XObject /Subtype /Image /Width {pxW} /Height {pxH} /ColorSpace /DeviceRGB /BitsPerComponent 8 /Filter /FlateDecode /Length {compressed.Length} >>\nstream\n");
            ms.Write(compressed);
            Write("\nendstream\nendobj\n");
        }

        var xref = ms.Position;
        Write($"xref\n0 {offsets.Count + 1}\n0000000000 65535 f \n");
        foreach (var offset in offsets)
        {
            Write($"{offset:D10} 00000 n \n");
        }

        Write($"trailer\n<< /Size {offsets.Count + 1} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n");
        return ms.ToArray();
    }

    private static string F(double value) => value.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);
}
