using System.Globalization;
using System.IO.Compression;
using System.Security;
using System.Security.Cryptography;
using System.Text;
using PrintingTools.Core;
using PrintingTools.Core.Geometry;
using PrintingTools.Documents.Fonts;

namespace PrintingTools.Documents.Rendering;

/// <summary>Writes pages as an XPS package (ECMA-388 in the Microsoft namespaces that the Windows spooler reads).</summary>
internal sealed class XpsWriter
{
    private const string Schema = "http://schemas.microsoft.com/xps/2005/06";
    private const string Relationships = "http://schemas.openxmlformats.org/package/2006/relationships";

    private readonly Dictionary<OpenTypeFont, (string Uri, HashSet<int> Glyphs)> _fonts = new();
    private readonly Dictionary<DocumentImage, string> _images = new();

    private XpsWriter()
    {
    }

    public static byte[] Write(IReadOnlyList<PrintPage> pages, string? title, CancellationToken cancellationToken)
    {
        using var output = new MemoryStream();
        using (var package = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true))
        {
            new XpsWriter().WritePackage(package, pages, title, cancellationToken);
        }

        return output.ToArray();
    }

    private void WritePackage(ZipArchive package, IReadOnlyList<PrintPage> pages, string? title, CancellationToken cancellationToken)
    {
        Part(package, "[Content_Types].xml",
            "<Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\">"
            + "<Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/>"
            + "<Default Extension=\"xml\" ContentType=\"application/vnd.openxmlformats-package.core-properties+xml\"/>"
            + "<Default Extension=\"fdseq\" ContentType=\"application/vnd.ms-package.xps-fixeddocumentsequence+xml\"/>"
            + "<Default Extension=\"fdoc\" ContentType=\"application/vnd.ms-package.xps-fixeddocument+xml\"/>"
            + "<Default Extension=\"fpage\" ContentType=\"application/vnd.ms-package.xps-fixedpage+xml\"/>"
            + "<Default Extension=\"odttf\" ContentType=\"application/vnd.ms-package.obfuscated-opentype\"/>"
            + "<Default Extension=\"png\" ContentType=\"image/png\"/><Default Extension=\"jpg\" ContentType=\"image/jpeg\"/></Types>");

        var hasTitle = !string.IsNullOrEmpty(title);
        Part(package, "_rels/.rels",
            $"<Relationships xmlns=\"{Relationships}\"><Relationship Id=\"R0\" Type=\"{Schema}/fixedrepresentation\" Target=\"/FixedDocSeq.fdseq\"/>"
            + (hasTitle ? "<Relationship Id=\"R1\" Type=\"http://schemas.openxmlformats.org/package/2006/relationships/metadata/core-properties\" Target=\"/docProps/core.xml\"/>" : string.Empty)
            + "</Relationships>");
        if (hasTitle)
        {
            Part(package, "docProps/core.xml",
                "<coreProperties xmlns=\"http://schemas.openxmlformats.org/package/2006/metadata/core-properties\" xmlns:dc=\"http://purl.org/dc/elements/1.1/\">"
                + $"<dc:title>{Escape(title!)}</dc:title></coreProperties>");
        }

        Part(package, "FixedDocSeq.fdseq", $"<FixedDocumentSequence xmlns=\"{Schema}\"><DocumentReference Source=\"/Documents/1/FixedDoc.fdoc\"/></FixedDocumentSequence>");
        Part(package, "Documents/1/FixedDoc.fdoc",
            $"<FixedDocument xmlns=\"{Schema}\">{string.Concat(pages.Select((_, i) => $"<PageContent Source=\"Pages/{i + 1}.fpage\"/>"))}</FixedDocument>");

        for (var i = 0; i < pages.Count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var size = PageComposer.PageSize(pages[i]);
            var sink = new MarkupSink(this);
            PageComposer.Compose(pages[i], sink);
            Part(package, $"Documents/1/Pages/{i + 1}.fpage",
                $"<FixedPage xmlns=\"{Schema}\" xml:lang=\"und\" Width=\"{N(size.Width)}\" Height=\"{N(size.Height)}\">{sink}</FixedPage>");
            if (sink.Resources.Count > 0)
            {
                Part(package, $"Documents/1/Pages/_rels/{i + 1}.fpage.rels",
                    $"<Relationships xmlns=\"{Relationships}\">"
                    + string.Concat(sink.Resources.Select((uri, r) => $"<Relationship Id=\"R{r}\" Type=\"{Schema}/required-resource\" Target=\"{uri}\"/>"))
                    + "</Relationships>");
            }
        }

        foreach (var (image, uri) in _images)
        {
            Part(package, uri[1..], image.Data);
        }

        foreach (var (font, (uri, glyphs)) in _fonts)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var file = font.CreateSubset(glyphs, full: true);
            Obfuscate(file, Path.GetFileNameWithoutExtension(uri));
            Part(package, uri[1..], file);
        }
    }

    /// <summary>XORs the first 32 bytes with the GUID in the part name, last byte first, as the XPS specification requires.</summary>
    internal static void Obfuscate(Span<byte> font, string guid)
    {
        var key = Convert.FromHexString(guid.Replace("-", string.Empty, StringComparison.Ordinal));
        for (var i = 0; i < 32; i++)
        {
            font[i] ^= key[15 - i % 16];
        }
    }

    private string FontUri(OpenTypeFont font)
    {
        if (!_fonts.TryGetValue(font, out var entry))
        {
            // Stable for the same document; it only has to be unique inside the package.
            var id = new Guid(SHA256.HashData(Encoding.UTF8.GetBytes($"{font.Name}/{_fonts.Count}")).AsSpan(0, 16));
            _fonts[font] = entry = ($"/Resources/Fonts/{id.ToString("D").ToUpperInvariant()}.odttf", new HashSet<int>());
        }

        return entry.Uri;
    }

    private static void Part(ZipArchive package, string name, string xml) =>
        Part(package, name, Encoding.UTF8.GetBytes("<?xml version=\"1.0\" encoding=\"utf-8\"?>" + xml));

    private static void Part(ZipArchive package, string name, byte[] data)
    {
        var entry = package.CreateEntry(name, CompressionLevel.Optimal);
        entry.LastWriteTime = new DateTimeOffset(1980, 1, 1, 0, 0, 0, TimeSpan.Zero); // same input, same bytes
        using var stream = entry.Open();
        stream.Write(data);
    }

    private static string Escape(string text) =>
        SecurityElement.Escape(new string(text.Where(c => c >= ' ' && c is not ('￾' or '￿')).ToArray()))!;

    private static string N(double value) => value.ToString("0.######", CultureInfo.InvariantCulture);

    private sealed class MarkupSink : IPageSink
    {
        private readonly XpsWriter _writer;
        private readonly StringBuilder _markup = new();

        public MarkupSink(XpsWriter writer) => _writer = writer;

        public SortedSet<string> Resources { get; } = new(StringComparer.Ordinal);

        public void PushClip(Rect r) => _markup.Append($"<Canvas Clip=\"{Geometry(r)}\">");

        public void PushTransform(Matrix m) =>
            _markup.Append($"<Canvas RenderTransform=\"{N(m.M11)},{N(m.M12)},{N(m.M21)},{N(m.M22)},{N(m.M31)},{N(m.M32)}\">");

        public void Pop() => _markup.Append("</Canvas>");

        public void Draw(DrawCommand command)
        {
            switch (command)
            {
                case RectangleCommand(var r, var color):
                    _markup.Append($"<Path Data=\"{Geometry(r)}\" Fill=\"{Fill(color)}\"/>");
                    break;
                case ImageCommand(var r, var image):
                    if (!_writer._images.TryGetValue(image, out var uri))
                    {
                        _writer._images[image] = uri = $"/Resources/Images/{_writer._images.Count + 1}.{(image.IsJpeg ? "jpg" : "png")}";
                    }

                    Resources.Add(uri);
                    // The viewbox is in 1/96 inch, which depends on the resolution stored in the file; a relative one does not exist
                    // in XPS, so it uses the resolution XPS consumers read from the image.
                    var (dpiX, dpiY) = image.ReadResolution();
                    _markup.Append(
                        $"<Path Data=\"{Geometry(r)}\"><Path.Fill><ImageBrush ImageSource=\"{uri}\" ViewboxUnits=\"Absolute\" ViewportUnits=\"Absolute\""
                        + $" TileMode=\"None\" Viewbox=\"0,0,{N(image.PixelWidth * 96 / dpiX)},{N(image.PixelHeight * 96 / dpiY)}\""
                        + $" Viewport=\"{N(r.X)},{N(r.Y)},{N(r.Width)},{N(r.Height)}\"/></Path.Fill></Path>");
                    break;
                case TextCommand text:
                    DrawText(text);
                    break;
            }
        }

        public override string ToString() => _markup.ToString();

        private void DrawText(TextCommand text)
        {
            var uri = _writer.FontUri(text.Font);
            Resources.Add(uri);
            var glyphs = _writer._fonts[text.Font].Glyphs;
            var indices = new StringBuilder();
            var unicode = new StringBuilder();
            foreach (var (glyph, rune) in text.Glyphs)
            {
                glyphs.Add(glyph);
                unicode.Append(rune.ToString());
                indices.Append(indices.Length > 0 ? ";" : string.Empty)
                    .Append(rune.IsBmp ? string.Empty : "(2:1)") // two UTF-16 units make one glyph
                    .Append(CultureInfo.InvariantCulture, $"{glyph},{N(text.Font.GetAdvance(glyph) * 100d / text.Font.UnitsPerEm)}");
            }

            var characters = Escape(unicode.ToString());
            _markup.Append(
                $"<Glyphs FontUri=\"{uri}\" FontRenderingEmSize=\"{N(text.EmSize)}\" OriginX=\"{N(text.Baseline.X)}\" OriginY=\"{N(text.Baseline.Y)}\""
                + $" Fill=\"{Fill(text.Color)}\" UnicodeString=\"{(characters.StartsWith('{') ? "{}" : string.Empty)}{characters}\" Indices=\"{indices}\"/>");
        }

        private static string Geometry(Rect r) => $"M{N(r.X)},{N(r.Y)} L{N(r.Right)},{N(r.Y)} {N(r.Right)},{N(r.Bottom)} {N(r.X)},{N(r.Bottom)} Z";

        private static string Fill(DocumentColor c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";
    }
}
