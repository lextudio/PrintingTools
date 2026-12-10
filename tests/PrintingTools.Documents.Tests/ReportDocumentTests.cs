using PrintingTools.Core;
using PrintingTools.Core.Geometry;
using Xunit;

namespace PrintingTools.Documents.Tests;

public class ReportDocumentTests
{
    // 10-point text in a font whose characters are all half an em wide: 480 DIPs hold 72 characters.
    private static readonly TextStyle Ten = new() { Size = 10, LineSpacing = 1, SpaceAfter = 0 };
    private static readonly FontSet Fonts = new(TestFont.Create("abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789 -/，。（）中文字"));

    private static ReportOptions Options() => new()
    {
        Paper = new PageMediaSize("test", 432, 432), // 6 x 6 inches
        Margins = new Thickness(0.5),
        Fonts = Fonts,
    };

    private static ReportDocument Report() => new(Options());

    private static List<string> Lines(string text, double characters) =>
        TextLayout.Break(text, Ten, Fonts, characters * 10 * 96 / 72 / 2).Select(Text).ToList();

    private static string Text(TextLine line)
    {
        var commands = new List<DrawCommand>();
        line.Draw(commands, 0, 0, 1000);
        return string.Concat(commands.Cast<TextCommand>().SelectMany(c => c.Glyphs).Select(g => g.Rune.ToString()));
    }

    private static List<string> PageText(DocumentPageContent page) =>
        page.Commands.OfType<TextCommand>().Select(c => string.Concat(c.Glyphs.Select(g => g.Rune.ToString())).Trim()).ToList();

    [Fact]
    public void WrapsAtSpacesKeepsLineBreaksAndSplitsLongWords()
    {
        Assert.Equal(new[] { "one two ", "three" }, Lines("one two three", 8));
        Assert.Equal(new[] { "one", "", "two" }, Lines("one\r\n\r\ntwo", 8));
        Assert.Equal(new[] { "abcdefgh", "ij" }, Lines("abcdefghij", 8));
        Assert.Equal(new[] { "  a", "    b" }, Lines("  a\n\tb", 8));
        Assert.Equal(new[] { "a" }, Lines("a", 0.1)); // always makes progress
    }

    [Fact]
    public void WrapsIdeographsAnywhereExceptAroundPunctuation()
    {
        Assert.Equal(new[] { "中文字中", "文字" }, Lines("中文字中文字", 4));
        Assert.Equal(new[] { "中文字", "中，文" }, Lines("中文字中，文", 4));
        Assert.Equal(new[] { "中文字", "（中）" }, Lines("中文字（中）", 4));
    }

    [Fact]
    public void AlignmentIgnoresTrailingSpaces()
    {
        var line = TextLayout.Break("ab  ", Ten with { Alignment = HorizontalAlignment.Right }, Fonts, 1000)[0];
        var commands = new List<DrawCommand>();
        line.Draw(commands, 0, 0, 100);
        Assert.Equal(100 - 2 * 10 * 96 / 72d / 2, Assert.IsType<TextCommand>(Assert.Single(commands)).Baseline.X, 6);
    }

    [Fact]
    public void TextFlowsOntoNewPagesWithHeaderAndFooter()
    {
        var options = Options();
        options.Header = "report";
        options.Footer = "{page}/{pages}";
        // 480 DIPs of 13.33-DIP lines: 36 per page.
        var pages = new ReportDocument(options).AddParagraph(string.Join('\n', Enumerable.Range(1, 40)), Ten).LayOut();

        Assert.Equal(2, pages.Count);
        Assert.Contains("36", PageText(pages[0]));
        Assert.DoesNotContain("37", PageText(pages[0]));
        Assert.Contains("1/2", PageText(pages[0]));
        Assert.Contains("2/2", PageText(pages[1]));
        Assert.All(pages, p => Assert.Contains("report", PageText(p)));
        Assert.All(pages.SelectMany(p => p.Commands).OfType<TextCommand>(), c => Assert.InRange(c.Baseline.Y, 0, 576));
    }

    [Fact]
    public void HeadingMovesToTheNextPageWithItsText()
    {
        var pages = Report().AddSpace(330).AddHeading("heading", 3).AddParagraph("text", Ten).LayOut();
        Assert.Equal(2, pages.Count);
        Assert.Empty(PageText(pages[0]));
        Assert.Equal(new[] { "heading", "text" }, PageText(pages[1]));
    }

    [Fact]
    public void TableRepeatsItsHeaderAndKeepsRowsWhole()
    {
        var rows = Enumerable.Range(1, 60).Select(i => new[] { $"row{i}", "x" }).ToList();
        var pages = Report().AddTable(new TableColumn[] { new("Name", 3), new("Value") }, rows, Ten).LayOut();

        Assert.True(pages.Count > 1);
        Assert.All(pages, p => Assert.Equal("Name", PageText(p)[0]));
        Assert.Equal(rows.Select(r => r[0]), pages.SelectMany(PageText).Where(t => t.StartsWith("row")));
        Assert.All(pages.SelectMany(p => p.Commands).OfType<TextCommand>(), c => Assert.InRange(c.Baseline.Y, 48, 528));
    }

    [Fact]
    public void ARowTallerThanAPageContinuesWithoutLosingLines()
    {
        var lines = Enumerable.Range(1, 100).Select(i => $"line{i}").ToList();
        var pages = Report().AddTable(new TableColumn[] { new("A"), new("B") }, new[] { new[] { string.Join('\n', lines), "once" } }, Ten).LayOut();

        Assert.Equal(lines, pages.SelectMany(PageText).Where(t => t.StartsWith("line")));
        Assert.Single(pages.SelectMany(PageText), "once");
        Assert.All(pages.SelectMany(p => p.Commands).OfType<TextCommand>(), c => Assert.InRange(c.Baseline.Y, 48, 528));
    }

    [Fact]
    public void ALineTallerThanThePageStillEnds()
    {
        var huge = Ten with { Size = 600 };
        Assert.NotEmpty(Report().AddTable(new TableColumn[] { new("A") }, new[] { new[] { "a\nb" } }, huge).LayOut());
        Assert.NotEmpty(Report().AddParagraph("a\nb", huge).LayOut());
    }

    [Fact]
    public void RejectsBadTables()
    {
        Assert.Throws<ArgumentException>(() => Report().AddTable(Array.Empty<TableColumn>(), Array.Empty<string[]>()));
        Assert.Throws<ArgumentException>(() => Report().AddTable(new TableColumn[] { new("A") }, new[] { new[] { "a", "b" } }));
        Assert.Single(Report().AddTable(new TableColumn[] { new("A") }, Array.Empty<string[]>()).LayOut());
    }

    [Fact]
    public void LargeImagesShrinkToThePage()
    {
        var image = DocumentImage.FromBytes(ImageTests.Png(8, 0, new byte[] { 0, 1 }, width: 1, height: 1));
        var pages = Report().AddSpace(10).AddImage(image, width: 20, HorizontalAlignment.Center).LayOut();
        Assert.Equal(2, pages.Count); // it needs a whole page
        Assert.Equal(new Rect(48, 48, 480, 480), Assert.IsType<ImageCommand>(Assert.Single(pages[1].Commands)).Bounds);
    }

    [Fact]
    public void PrintRequestKeepsPagesPaperAndMarginsThroughPagination()
    {
        var options = Options();
        options.Paper = CommonPageMediaSizes.A4;
        options.Orientation = PageOrientation.Landscape;
        options.Title = "Job";
        var request = new ReportDocument(options).AddParagraph("one").AddPageBreak().AddParagraph("two").CreatePrintRequest();

        Assert.Equal("Job", request.Description);
        Assert.False(request.Options!.ShowPrintDialog);
        Assert.Equal(CommonPageMediaSizes.A4, request.Ticket!.PageMediaSize);
        var pages = new PrintSession(request.Document, request.Options).Paginate();
        Assert.Equal(2, pages.Count);
        Assert.All(pages, p =>
        {
            Assert.Equal(842 * 96 / 72d, p.Metrics!.PageSize.Width, 6);
            Assert.Equal(595 * 96 / 72d, p.Metrics.PageSize.Height, 6);
            Assert.Equal(Matrix.Identity, p.Metrics.GetContentTransform());
        });
    }
}
