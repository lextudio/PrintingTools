using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using PrintingTools.Core;
using PrintingTools.Core.Geometry;
using PrintingTools.Core.Rendering;
using PrintingTools.Documents.Fonts;
using PrintingTools.Documents.Rendering;
using Xunit;

namespace PrintingTools.Documents.Tests;

public class WriterTests
{
    private static ReportDocument Report(string text = "AB 中", string? title = "Title 标题")
    {
        var fonts = new FontSet(TestFont.Create("AB {", "Latin"), fallbacks: new[] { TestFont.Create("中😀", "Cjk") });
        return new ReportDocument(new ReportOptions { Fonts = fonts, Title = title }).AddParagraph(text);
    }

    /// <summary>Splits a PDF into objects through its cross-reference table, so wrong offsets fail the test.</summary>
    private static Dictionary<int, string> Objects(byte[] pdf)
    {
        var text = Encoding.Latin1.GetString(pdf);
        var xref = int.Parse(Regex.Match(text, @"startxref\n(\d+)\n%%EOF\n$").Groups[1].Value);
        Assert.StartsWith("xref\n", text[xref..]);
        var offsets = Regex.Matches(text[xref..], @"(\d{10}) 00000 n \n").Select(m => int.Parse(m.Groups[1].Value)).ToList();
        return offsets.Select((offset, i) =>
        {
            Assert.StartsWith($"{i + 1} 0 obj\n", text[offset..]);
            return (Id: i + 1, Body: text[offset..text.IndexOf("\nendobj\n", offset, StringComparison.Ordinal)]);
        }).ToDictionary(o => o.Id, o => o.Body);
    }

    private static byte[] StreamData(string body)
    {
        var start = body.IndexOf("stream\n", StringComparison.Ordinal) + 7;
        var length = int.Parse(Regex.Match(body, @"/Length (\d+) >>").Groups[1].Value);
        using var zlib = new ZLibStream(new MemoryStream(Encoding.Latin1.GetBytes(body.Substring(start, length))), CompressionMode.Decompress);
        using var data = new MemoryStream();
        zlib.CopyTo(data);
        return data.ToArray();
    }

    [Fact]
    public void PdfHasTextWithEmbeddedSubsetsAndAUnicodeMap()
    {
        var objects = Objects(Report().ToPdf());
        var content = Encoding.ASCII.GetString(StreamData(objects.Values.Single(o => o.Contains("0 obj\n<<  /Filter") && Encoding.ASCII.GetString(StreamData(o)).Contains(" Tj"))));
        Assert.Contains("<000100020003> Tj", content);
        Assert.Contains("<0001> Tj", content);

        Assert.Contains(objects.Values, o => o.Contains("/Subtype /Type0 /BaseFont") && o.Contains("+Latin"));
        Assert.Contains(objects.Values, o => o.Contains("/Subtype /Type0 /BaseFont") && o.Contains("+Cjk"));
        Assert.Contains(objects.Values, o => o.Contains("/W [1 [500] 2 [500] 3 [500]]"));
        Assert.Contains(objects.Values, o => o.Contains("/Title <FEFF" + Convert.ToHexString(Encoding.BigEndianUnicode.GetBytes("Title 标题"))));
        Assert.Contains(objects.Values, o => o.Contains("/FlateDecode") && Encoding.ASCII.GetString(StreamData(o)).Contains("<0001> <4E2D>"));
        Assert.Contains(objects.Values, o => o.Contains("/MediaBox [0 0 612 792]"));
    }

    [Fact]
    public void OutputIsDeterministic()
    {
        Assert.Equal(Report().ToPdf(), Report().ToPdf());
        Assert.Equal(Report().ToXps(), Report().ToXps());
    }

    [Fact]
    public void PdfImagesCarryTransparency()
    {
        var image = DocumentImage.FromBytes(ImageTests.Png(8, 6, new byte[] { 0, 1, 2, 3, 4 }, 1, 1));
        var objects = Objects(Report().AddImage(image).AddImage(image).ToPdf());
        var picture = Assert.Single(objects.Values, o => o.Contains("/SMask"));
        Assert.Equal(new byte[] { 1, 2, 3 }, StreamData(picture));
        Assert.Equal(new byte[] { 4 }, StreamData(objects[int.Parse(Regex.Match(picture, @"/SMask (\d+) 0 R").Groups[1].Value)]));
    }

    [Theory]
    [InlineData(PrintLayoutKind.NUp, 1)]
    [InlineData(PrintLayoutKind.Booklet, 2)]
    [InlineData(PrintLayoutKind.Poster, 8)]
    public void AdvancedLayoutsRender(PrintLayoutKind layout, int expectedPages)
    {
        var request = Report().AddPageBreak().AddParagraph("B").CreatePrintRequest();
        request.Options!.LayoutKind = layout;
        (request.Options.NUpRows, request.Options.NUpColumns, request.Options.PosterTileCount) = (1, 2, 4);
        var pages = PrintRenderPipeline.CollectPages(new PrintSession(request.Document, request.Options), new Vector(300, 300));
        var renderer = new DocumentRenderService();

        PrintRenderPipeline.EnsureRenderable(pages, renderer);
        Assert.Equal(expectedPages, pages.Count);
        Assert.Equal(expectedPages, Objects(renderer.CreatePdf(pages)).Values.Count(o => o.Contains("/Type /Page ")));
        using var xps = new ZipArchive(new MemoryStream(renderer.CreateXps(pages)));
        Assert.Equal(expectedPages, xps.Entries.Count(e => e.Name.EndsWith(".fpage")));
    }

    [Fact]
    public void XpsPartsAreLinkedAndFontsCanBeRecovered()
    {
        var image = DocumentImage.FromBytes(ImageTests.Png(8, 0, new byte[] { 0, 1 }, 1, 1));
        using var xps = new ZipArchive(new MemoryStream(Report("{A 中😀").AddImage(image).ToXps()));
        XDocument Xml(string name)
        {
            using var stream = xps.GetEntry(name)!.Open();
            return XDocument.Load(stream);
        }

        Assert.All(xps.Entries.Where(e => e.Name.EndsWith(".xml") || e.Name.EndsWith(".rels") || e.Name.StartsWith("Fixed")), e => Xml(e.FullName));
        var page = Xml("Documents/1/Pages/1.fpage");
        var glyphs = page.Descendants().Where(e => e.Name.LocalName == "Glyphs").ToList();
        Assert.Equal("{}{A ", glyphs[0].Attribute("UnicodeString")!.Value);
        Assert.Equal("中😀", glyphs[1].Attribute("UnicodeString")!.Value);
        Assert.Equal("1,50;(2:1)2,50", glyphs[1].Attribute("Indices")!.Value);

        var used = glyphs.Select(g => g.Attribute("FontUri")!.Value)
            .Concat(page.Descendants().Where(e => e.Name.LocalName == "ImageBrush").Select(e => e.Attribute("ImageSource")!.Value)).Distinct().Order();
        Assert.Equal(used, Xml("Documents/1/Pages/_rels/1.fpage.rels").Root!.Elements().Select(e => e.Attribute("Target")!.Value).Order());
        Assert.All(used, uri => Assert.NotNull(xps.GetEntry(uri[1..])));

        var fontUri = glyphs[1].Attribute("FontUri")!.Value;
        using var font = new MemoryStream();
        using (var stream = xps.GetEntry(fontUri[1..])!.Open())
        {
            stream.CopyTo(font);
        }

        XpsWriter.Obfuscate(font.GetBuffer(), Path.GetFileNameWithoutExtension(fontUri)); // its own inverse
        Assert.Equal(2, OpenTypeFont.Load(font, 0, "xps").GetGlyph(0x1F600));
    }

    [Fact]
    public void BitmapsAreRefusedWithAHint()
    {
        var ex = Assert.Throws<NotSupportedException>(() => new DocumentRenderService().RenderBitmaps(Array.Empty<PrintPage>(), new Vector(96, 96)));
        Assert.Contains("PdfOutputPath", ex.Message);
    }

    [Fact]
    public void TheWholeChainRunsWithoutAUiFramework()
    {
        Report().ToPdf();
        var references = typeof(ReportDocument).Assembly.GetReferencedAssemblies().Select(a => a.Name!).ToList();
        Assert.DoesNotContain(references, r => r.StartsWith("Presentation") || r is "WindowsBase" or "System.Xaml" or "System.Printing");
    }
}
