using System.Globalization;
using System.IO.Compression;
using System.Text;
using PrintingTools.Core;
using PrintingTools.Core.Geometry;
using PrintingTools.Documents.Fonts;

namespace PrintingTools.Documents.Rendering;

/// <summary>Writes pages as PDF 1.4 with text as text. Every font becomes one Identity-H composite font holding a subset.</summary>
internal sealed class PdfWriter
{
    private const double PointsPerDip = 72d / 96d;

    private readonly MemoryStream _output = new();
    private readonly List<long> _offsets = new();
    private readonly Dictionary<OpenTypeFont, (int Id, SortedDictionary<int, Rune> Glyphs)> _fonts = new();
    private readonly Dictionary<DocumentImage, int> _images = new();

    private PdfWriter()
    {
    }

    public static byte[] Write(IReadOnlyList<PrintPage> pages, string? title, CancellationToken cancellationToken)
    {
        var writer = new PdfWriter();
        writer.WriteDocument(pages, title, cancellationToken);
        return writer._output.ToArray();
    }

    private void WriteDocument(IReadOnlyList<PrintPage> pages, string? title, CancellationToken cancellationToken)
    {
        Text("%PDF-1.4\n%");
        _output.Write(new byte[] { 0xE2, 0xE3, 0xCF, 0xD3, (byte)'\n' }); // marks the file as binary

        var catalog = Reserve();
        var tree = Reserve();
        var resources = Reserve();
        var kids = new List<int>();
        foreach (var page in pages)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var size = PageComposer.PageSize(page);
            var height = size.Height * PointsPerDip;
            var sink = new ContentSink(this);
            // Draw in the page model's own space: device-independent pixels, origin at the top left, y down.
            sink.Append($"{N(PointsPerDip)} 0 0 {N(-PointsPerDip)} 0 {N(height)} cm\n");
            PageComposer.Compose(page, sink);

            var content = Reserve();
            Stream(content, string.Empty, Encoding.ASCII.GetBytes(sink.ToString()));
            var id = Reserve();
            Object(id, $"<< /Type /Page /Parent {tree} 0 R /MediaBox [0 0 {N(size.Width * PointsPerDip)} {N(height)}] /Resources {resources} 0 R /Contents {content} 0 R >>");
            kids.Add(id);
        }

        foreach (var (image, id) in _images)
        {
            cancellationToken.ThrowIfCancellationRequested();
            WriteImage(id, image);
        }

        foreach (var (font, (id, glyphs)) in _fonts)
        {
            cancellationToken.ThrowIfCancellationRequested();
            WriteFont(id, font, glyphs);
        }

        Object(resources,
            $"<< /Font << {string.Join(' ', _fonts.Values.Select(f => $"/F{f.Id} {f.Id} 0 R"))} >>"
            + $" /XObject << {string.Join(' ', _images.Values.Select(i => $"/I{i} {i} 0 R"))} >> >>");
        Object(tree, $"<< /Type /Pages /Count {kids.Count} /Kids [{string.Join(' ', kids.Select(k => $"{k} 0 R"))}] >>");
        Object(catalog, $"<< /Type /Catalog /Pages {tree} 0 R >>");
        var info = Reserve();
        var titleEntry = string.IsNullOrEmpty(title) ? string.Empty : $" /Title <FEFF{Convert.ToHexString(Encoding.BigEndianUnicode.GetBytes(title))}>";
        Object(info, $"<< /Producer (PrintingTools){titleEntry} >>");

        var xref = _output.Position;
        Text($"xref\n0 {_offsets.Count + 1}\n0000000000 65535 f \n");
        foreach (var offset in _offsets)
        {
            Text($"{offset:D10} 00000 n \n");
        }

        Text($"trailer\n<< /Size {_offsets.Count + 1} /Root {catalog} 0 R /Info {info} 0 R >>\nstartxref\n{xref}\n%%EOF\n");
    }

    private void WriteFont(int id, OpenTypeFont font, SortedDictionary<int, Rune> glyphs)
    {
        double Scale(double units) => units * 1000 / font.UnitsPerEm;

        var used = glyphs.Keys.ToHashSet();
        var tag = new string(Enumerable.Range(0, 6).Select(i => (char)('A' + id / (int)Math.Pow(26, i) % 26)).ToArray());
        var name = $"{tag}+{font.Name}";
        int descendant = Reserve(), descriptor = Reserve(), program = Reserve(), unicode = Reserve();

        // With Identity-H the codes in the content streams are CIDs.
        var byCid = glyphs.Select(g => (Cid: font.GetCid(g.Key), Glyph: g.Key, Rune: g.Value)).OrderBy(g => g.Cid).ToList();
        var widths = string.Join(' ', byCid.Select(g => $"{g.Cid} [{N(Scale(font.GetAdvance(g.Glyph)))}]"));
        Object(id, $"<< /Type /Font /Subtype /Type0 /BaseFont /{name} /Encoding /Identity-H /DescendantFonts [{descendant} 0 R] /ToUnicode {unicode} 0 R >>");
        Object(descendant,
            $"<< /Type /Font /Subtype /{(font.IsCff ? "CIDFontType0" : "CIDFontType2")} /BaseFont /{name}"
            + " /CIDSystemInfo << /Registry (Adobe) /Ordering (Identity) /Supplement 0 >>"
            + $" /FontDescriptor {descriptor} 0 R /W [{widths}]{(font.IsCff ? string.Empty : " /CIDToGIDMap /Identity")} >>");
        var (xMin, yMin, xMax, yMax) = font.Bounds;
        Object(descriptor,
            $"<< /Type /FontDescriptor /FontName /{name} /Flags 4 /FontBBox [{N(Scale(xMin))} {N(Scale(yMin))} {N(Scale(xMax))} {N(Scale(yMax))}]"
            + $" /ItalicAngle 0 /Ascent {N(Scale(font.Ascent))} /Descent {N(Scale(-font.Descent))} /CapHeight {N(Scale(font.Ascent))} /StemV 80"
            + $" /{(font.IsCff ? "FontFile3" : "FontFile2")} {program} 0 R >>");
        if (font.IsCff)
        {
            Stream(program, "/Subtype /CIDFontType0C", font.CreateCffSubset(used));
        }
        else
        {
            var file = font.CreateSubset(used, full: false);
            Stream(program, $"/Length1 {file.Length}", file);
        }

        var map = new StringBuilder(
            "/CIDInit /ProcSet findresource begin\n12 dict begin\nbegincmap\n/CIDSystemInfo << /Registry (Adobe) /Ordering (UCS) /Supplement 0 >> def\n"
            + "/CMapName /Adobe-Identity-UCS def\n/CMapType 2 def\n1 begincodespacerange\n<0000> <FFFF>\nendcodespacerange\n");
        foreach (var chunk in byCid.Chunk(100))
        {
            map.Append(CultureInfo.InvariantCulture, $"{chunk.Length} beginbfchar\n");
            foreach (var (cid, _, rune) in chunk)
            {
                map.Append(CultureInfo.InvariantCulture, $"<{cid:X4}> <{Convert.ToHexString(Encoding.BigEndianUnicode.GetBytes(rune.ToString()))}>\n");
            }

            map.Append("endbfchar\n");
        }

        map.Append("endcmap\nCMapName currentdict /CMap defineresource pop\nend\nend\n");
        Stream(unicode, string.Empty, Encoding.ASCII.GetBytes(map.ToString()));
    }

    private void WriteImage(int id, DocumentImage image)
    {
        var common = $"/Type /XObject /Subtype /Image /Width {image.PixelWidth} /Height {image.PixelHeight} /BitsPerComponent 8";
        if (image.IsJpeg)
        {
            var space = image.Components switch { 1 => "DeviceGray", 3 => "DeviceRGB", _ => "DeviceCMYK" };
            var decode = image.InvertedCmyk ? " /Decode [1 0 1 0 1 0 1 0]" : string.Empty; // Adobe stores CMYK inverted
            Stream(id, $"{common} /ColorSpace /{space}{decode} /Filter /DCTDecode", image.Data, compress: false);
            return;
        }

        var (rgb, alpha) = image.DecodePng();
        var mask = string.Empty;
        if (alpha is not null)
        {
            var maskId = Reserve();
            Stream(maskId, $"{common} /ColorSpace /DeviceGray", alpha);
            mask = $" /SMask {maskId} 0 R";
        }

        Stream(id, $"{common} /ColorSpace /DeviceRGB{mask}", rgb);
    }

    private int Reserve()
    {
        _offsets.Add(0);
        return _offsets.Count;
    }

    private void Object(int id, string body)
    {
        _offsets[id - 1] = _output.Position;
        Text($"{id} 0 obj\n{body}\nendobj\n");
    }

    private void Stream(int id, string entries, byte[] data, bool compress = true)
    {
        if (compress)
        {
            using var buffer = new MemoryStream();
            using (var deflate = new ZLibStream(buffer, CompressionLevel.Optimal, leaveOpen: true))
            {
                deflate.Write(data);
            }

            data = buffer.ToArray();
            entries += " /Filter /FlateDecode";
        }

        _offsets[id - 1] = _output.Position;
        Text($"{id} 0 obj\n<< {entries} /Length {data.Length} >>\nstream\n");
        _output.Write(data);
        Text("\nendstream\nendobj\n");
    }

    private void Text(string text) => _output.Write(Encoding.ASCII.GetBytes(text));

    private static string N(double value) => value.ToString("0.####", CultureInfo.InvariantCulture);

    private sealed class ContentSink : IPageSink
    {
        private readonly PdfWriter _writer;
        private readonly StringBuilder _content = new();

        public ContentSink(PdfWriter writer) => _writer = writer;

        public void Append(string operators) => _content.Append(operators);

        public void PushClip(Rect r) => Append($"q {N(r.X)} {N(r.Y)} {N(r.Width)} {N(r.Height)} re W n\n");

        public void PushTransform(Matrix m)
        {
            // Four decimals are not enough for the scale of a large poster or a small tile.
            static string S(double value) => value.ToString("0.########", CultureInfo.InvariantCulture);
            Append($"q {S(m.M11)} {S(m.M12)} {S(m.M21)} {S(m.M22)} {S(m.M31)} {S(m.M32)} cm\n");
        }

        public void Pop() => Append("Q\n");

        public void Draw(DrawCommand command)
        {
            switch (command)
            {
                case RectangleCommand(var r, var color):
                    Append($"{Fill(color)} {N(r.X)} {N(r.Y)} {N(r.Width)} {N(r.Height)} re f\n");
                    break;
                case ImageCommand(var r, var image):
                    if (!_writer._images.TryGetValue(image, out var imageId))
                    {
                        _writer._images[image] = imageId = _writer.Reserve();
                    }

                    // Images and text are upright in y-up space, so undo the page's flip for them.
                    Append($"q {N(r.Width)} 0 0 {N(-r.Height)} {N(r.X)} {N(r.Bottom)} cm /I{imageId} Do Q\n");
                    break;
                case TextCommand text:
                    if (!_writer._fonts.TryGetValue(text.Font, out var font))
                    {
                        _writer._fonts[text.Font] = font = (_writer.Reserve(), new SortedDictionary<int, Rune>());
                    }

                    Append($"BT {Fill(text.Color)} /F{font.Id} {N(text.EmSize)} Tf 1 0 0 -1 {N(text.Baseline.X)} {N(text.Baseline.Y)} Tm <");
                    foreach (var (glyph, rune) in text.Glyphs)
                    {
                        font.Glyphs.TryAdd(glyph, rune);
                        _content.Append(text.Font.GetCid(glyph).ToString("X4", CultureInfo.InvariantCulture));
                    }

                    Append("> Tj ET\n");
                    break;
            }
        }

        public override string ToString() => _content.ToString();

        private static string Fill(DocumentColor c) => $"{N(c.R / 255d)} {N(c.G / 255d)} {N(c.B / 255d)} rg";
    }
}
