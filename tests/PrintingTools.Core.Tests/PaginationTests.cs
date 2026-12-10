using PrintingTools.Core.Geometry;
using PrintingTools.Core.Pagination;
using Xunit;

namespace PrintingTools.Core.Tests;

internal sealed class StubContent : IPrintContent
{
    public StubContent(double width, double height, PrintLayoutHints? hints = null)
    {
        Bounds = new Rect(0, 0, width, height);
        LayoutHints = hints;
    }

    public Rect Bounds { get; }

    public PrintLayoutHints? LayoutHints { get; }
}

internal sealed class InspectableContent : IPrintContentInspector, IPrintContent
{
    private readonly Rect?[] _descendantSelections;

    public InspectableContent(double width, double height, PrintLayoutHints? hints, params Rect?[] descendantSelections)
    {
        Bounds = new Rect(0, 0, width, height);
        LayoutHints = hints;
        _descendantSelections = descendantSelections;
    }

    public Rect Bounds { get; }

    public PrintLayoutHints? LayoutHints { get; }

    public IReadOnlyList<PrintingTools.Core.Rendering.VisualRenderMetadata> CollectRenderMetadata() => Array.Empty<PrintingTools.Core.Rendering.VisualRenderMetadata>();

    public IEnumerable<Rect?> EnumerateDescendantSelectionBounds() => _descendantSelections;
}

public class PaginationTests
{
    private static PrintPage Page(double w, double h) =>
        new(new StubContent(w, h), PrintPageSettings.Default, false);

    [Fact]
    public void MetricsUseContentBoundsWhenNoTargetSizeIsGiven()
    {
        var metrics = PrintPageMetrics.Create(new StubContent(300, 200), PrintPageSettings.Default);
        Assert.Equal(new Size(300, 200), metrics.PageSize);
        Assert.Equal(new Rect(0, 0, 300, 200), metrics.ContentRect);
        Assert.Equal(new PixelSize(300, 200), metrics.PagePixelSize);
    }

    [Fact]
    public void MetricsSubtractMarginsAndHonourSelection()
    {
        var settings = new PrintPageSettings
        {
            TargetSize = new Size(400, 300),
            Margins = new Thickness(10, 20, 30, 40),
            SelectionBounds = new Rect(50, 60, 100, 80)
        };
        var metrics = PrintPageMetrics.Create(new StubContent(1000, 1000), settings);
        Assert.Equal(new Rect(10, 20, 360, 240), metrics.ContentRect);
        Assert.Equal(new Rect(50, 60, 100, 80), metrics.VisualBounds);
        Assert.Equal(new Point(50, 60), metrics.ContentOffset);
    }

    [Fact]
    public void HintsOverrideFallbackSettingsOnly_WhereTheyAreSet()
    {
        var hints = new PrintLayoutHints { Scale = 0.5, Margins = new Thickness(7) };
        var fallback = new PrintPageSettings { TargetSize = new Size(100, 100), Scale = 2 };
        var effective = hints.CreateSettings(fallback);
        Assert.Equal(0.5, effective.Scale);
        Assert.Equal(new Thickness(7), effective.Margins);
        Assert.Equal(new Size(100, 100), effective.TargetSize);
        Assert.Same(fallback, PrintLayoutHints.Default.CreateSettings(fallback));
    }

    [Fact]
    public void NonPrintableContentIsRejectedByDocumentAndSkippedByBuilder()
    {
        var hidden = new StubContent(10, 10, new PrintLayoutHints { IsPrintable = false });
        var visible = new StubContent(20, 20);
        Assert.Throws<InvalidOperationException>(() => PrintDocument.FromContent(hidden));

        var session = new PrintSessionBuilder().AddContent(hidden).AddContent(visible).Build();
        using var pages = session.Document.CreateEnumerator();
        Assert.True(pages.MoveNext());
        Assert.Same(visible, pages.Current.Content);
        Assert.False(pages.MoveNext());
    }

    [Fact]
    public void DocumentEnumeratesOnePagePerContentAndKeepsPageBreakHint()
    {
        var content = new StubContent(100, 100, new PrintLayoutHints { IsPageBreakAfter = true });
        using var pages = PrintDocument.FromContent(content).CreateEnumerator();
        Assert.True(pages.MoveNext());
        Assert.Same(content, pages.Current.Content);
        Assert.True(pages.Current.IsPageBreakAfter);
        Assert.False(pages.MoveNext());
    }

    [Fact]
    public void NUpPlacesFourPagesOnOneSheetAsAnNUpSheetContent()
    {
        var options = new PrintOptions { LayoutKind = PrintLayoutKind.NUp, NUpRows = 2, NUpColumns = 2 };
        var pages = Enumerable.Range(0, 4).Select(_ => Page(200, 300)).ToList();
        var sheets = PrintPaginationUtilities.ApplyAdvancedLayout(pages, options);
        var sheet = Assert.Single(sheets);
        var content = Assert.IsType<NUpSheetContent>(sheet.Content);
        Assert.Equal(4, content.Tiles.Count);
        Assert.All(content.Tiles, t => Assert.True(content.Bounds.Contains(t.Bounds)));
    }

    public static TheoryData<int, int, PageOrientation> PosterGrids()
    {
        var data = new TheoryData<int, int, PageOrientation>();
        foreach (var orientation in new[] { PageOrientation.Portrait, PageOrientation.Landscape })
        {
            foreach (var (count, grid) in new[] { (4, 2), (5, 2), (6, 2), (8, 2), (9, 3), (15, 3), (16, 4), (64, 8) })
            {
                data.Add(count, grid, orientation);
            }
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(PosterGrids))]
    public void PosterShowsTheWholePageOnceAndKeepsItsProportions(int tileCount, int grid, PageOrientation orientation)
    {
        var options = new PrintOptions { LayoutKind = PrintLayoutKind.Poster, PosterTileCount = tileCount, Orientation = orientation, Margins = new Thickness(0.5) };
        var source = Assert.Single(Paginate(new StubContent(100, 100), options));
        var area = source.Metrics!.ContentRect;

        var sheets = PrintPaginationUtilities.ApplyAdvancedLayout(new[] { source }, options);

        Assert.Equal(grid * grid, sheets.Count);
        var windows = new List<Rect>();
        foreach (var tile in sheets.Select(s => Assert.IsType<PosterTileContent>(s.Content)))
        {
            var transform = tile.GetSourceTransform();
            Assert.Equal(grid, transform.M11, 9);
            Assert.Equal(grid, transform.M22, 9);
            // The part of the source page that the sheet's content area shows.
            windows.Add(new Rect(area.Size).TransformToAABB(transform.Invert()));
        }

        // Equal parts in reading order, without gaps or overlaps, that together are the whole content area.
        for (var i = 0; i < windows.Count; i++)
        {
            Assert.Equal(i % grid * area.Width / grid, windows[i].X, 6);
            Assert.Equal(i / grid * area.Height / grid, windows[i].Y, 6);
            Assert.Equal(area.Width / grid, windows[i].Width, 6);
            Assert.Equal(area.Height / grid, windows[i].Height, 6);
        }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void PosterWithTooFewSheetsKeepsThePage(int tileCount)
    {
        var pages = new[] { Page(600, 400) };
        Assert.Same(pages, PrintPaginationUtilities.ApplyAdvancedLayout(pages, new PrintOptions { LayoutKind = PrintLayoutKind.Poster, PosterTileCount = tileCount }));
    }

    [Fact]
    public void PosterTileTransformScalesByGridAndShiftsToTheTilesWindow()
    {
        var settings = new PrintPageSettings { TargetSize = new Size(300, 200), Margins = new Thickness(0), Scale = 1 };
        var content = new StubContent(900, 400);
        var metrics = PrintPageMetrics.Create(content, settings);
        var page = new PrintPage(content, settings, false, metrics);

        var tile = new PosterTileContent(page, metrics, row: 1, column: 2, rows: 2, columns: 3);
        var m = tile.GetSourceTransform();

        // Poster scale is baseScale * columns / rows; the tile window starts at (2 * 300/3, 1 * 200/2).
        Assert.Equal(3, m.M11, 9);
        Assert.Equal(2, m.M22, 9);
        var origin = m.Transform(new Point(200, 100));
        Assert.Equal(0, origin.X, 9);
        Assert.Equal(0, origin.Y, 9);
    }

    [Fact]
    public void ContentTransformScalesContentAndMovesItToTheContentRect()
    {
        var settings = new PrintPageSettings
        {
            TargetSize = new Size(400, 300),
            Margins = new Thickness(10, 20, 30, 40),
            Scale = 2
        };
        var metrics = PrintPageMetrics.Create(new StubContent(1000, 1000), settings);
        // Content point (5,6) -> scaled by 2 -> shifted to the content rect origin (10,20).
        var p = metrics.GetContentTransform().Transform(new Point(5, 6));
        Assert.Equal(20, p.X, 9);
        Assert.Equal(32, p.Y, 9);
    }

    private static IReadOnlyList<PrintPage> Paginate(IPrintContent content, PrintOptions options) =>
        PrintPaginationUtilities.ExpandPage(new PrintPage(content, PrintPageSettings.Default, false), options).ToList();

    [Fact]
    public void SelectionOnlyUnionsContentAndDescendantSelectionsFromTheInspector()
    {
        var content = new InspectableContent(
            500, 500,
            new PrintLayoutHints { SelectionBounds = new Rect(10, 10, 20, 20) },
            new Rect(100, 50, 30, 40),
            null,                 // a descendant without a selection is ignored
            new Rect(0, 0, 0, 0)); // empty selections are ignored too
        var options = new PrintOptions { SelectionOnlyRequested = true };

        var page = Assert.Single(Paginate(content, options));

        Assert.Equal(new Rect(10, 10, 120, 80), page.Settings.SelectionBounds);
        Assert.Equal(new Rect(10, 10, 120, 80), page.Metrics!.VisualBounds);
    }

    [Fact]
    public void SelectionOnlyWithoutAnySelectionProducesNoPages()
    {
        var content = new InspectableContent(500, 500, null, null, new Rect(5, 5, 0, 10));
        Assert.Empty(Paginate(content, new PrintOptions { SelectionOnlyRequested = true }));
        // Content that is not an inspector and has no hint behaves the same way.
        Assert.Empty(Paginate(new StubContent(500, 500), new PrintOptions { SelectionOnlyRequested = true }));
    }

    [Fact]
    public void ExplicitPageSelectionWinsOverInspectorSelections()
    {
        var content = new InspectableContent(500, 500, null, new Rect(300, 300, 50, 50));
        var settings = new PrintPageSettings { SelectionBounds = new Rect(1, 2, 30, 40) };
        var options = new PrintOptions { SelectionOnlyRequested = true };

        var page = Assert.Single(PrintPaginationUtilities.ExpandPage(new PrintPage(content, settings, false), options));

        Assert.Equal(new Rect(1, 2, 30, 40), page.Settings.SelectionBounds);
    }

    // ---- Characterization baseline for the page-setup math (hand-checked: 96 DIP per inch, default 0.5 in margins).

    private static PrintPage SetUp(double width, double height, PrintOptions options, PrintPageSettings? settings = null) =>
        Assert.Single(PrintPaginationUtilities.ExpandPage(new PrintPage(new StubContent(width, height), settings ?? PrintPageSettings.Default, false), options));

    [Fact]
    public void LetterPortraitUsesTheOptionMarginsInDeviceIndependentPixels()
    {
        var page = SetUp(200, 100, new PrintOptions());
        Assert.Equal(new Size(816, 1056), page.Settings.TargetSize);
        Assert.Equal(new Thickness(48, 48, 48, 48), page.Settings.Margins);
        Assert.Equal(new Rect(48, 48, 720, 960), page.Metrics!.ContentRect);
        Assert.Equal(new PixelSize(816, 1056), page.Metrics.PagePixelSize);
    }

    [Fact]
    public void LandscapeSwapsThePaperDimensions()
    {
        var page = SetUp(200, 100, new PrintOptions { Orientation = PageOrientation.Landscape });
        Assert.Equal(new Size(1056, 816), page.Settings.TargetSize);
        Assert.Equal(new Rect(48, 48, 960, 720), page.Metrics!.ContentRect);
    }

    [Fact]
    public void CustomPaperSizeIsConvertedFromInches()
    {
        var page = SetUp(200, 100, new PrintOptions { PaperSize = new Size(8.27, 11.69) });
        Assert.Equal(793.92, page.Settings.TargetSize!.Value.Width, 9);
        Assert.Equal(1122.24, page.Settings.TargetSize!.Value.Height, 9);
    }

    [Fact]
    public void CenteringSplitsTheLeftoverSpaceEvenlyOnTheCenteredAxisOnly()
    {
        var horizontal = SetUp(200, 100, new PrintOptions { CenterHorizontally = true });
        Assert.Equal(new Thickness(308, 48, 308, 48), horizontal.Settings.Margins); // 48 + (720 - 200) / 2

        var vertical = SetUp(200, 100, new PrintOptions { CenterVertically = true });
        Assert.Equal(new Thickness(48, 478, 48, 478), vertical.Settings.Margins);   // 48 + (960 - 100) / 2

        var scaled = SetUp(200, 100, new PrintOptions { CenterHorizontally = true }, new PrintPageSettings { Scale = 2 });
        Assert.Equal(new Thickness(208, 48, 208, 48), scaled.Settings.Margins);     // 48 + (720 - 200 * 2) / 2 = 48 + 160
    }

    [Fact]
    public void PrintableAreaMarginsFromPageSettingsOverrideTheOptionMargins()
    {
        var page = SetUp(200, 100, new PrintOptions { UsePrintableArea = true }, new PrintPageSettings { Margins = new Thickness(7) });
        Assert.Equal(new Thickness(7), page.Settings.Margins);

        var optionMargins = SetUp(200, 100, new PrintOptions { UsePrintableArea = false }, new PrintPageSettings { Margins = new Thickness(7) });
        Assert.Equal(new Thickness(48), optionMargins.Settings.Margins);
    }

    [Fact]
    public void BookletPadsWithBlankPagesToAMultipleOfFour()
    {
        var options = new PrintOptions { LayoutKind = PrintLayoutKind.Booklet };
        var pages = Enumerable.Range(0, 5).Select(_ => Page(200, 300)).ToList();
        var sheets = PrintPaginationUtilities.ApplyAdvancedLayout(pages, options);

        Assert.Equal(4, sheets.Count); // 8 logical pages (5 + 3 blanks) as 2-up sheets, front and back
        var contents = sheets.SelectMany(s => ((NUpSheetContent)s.Content).Tiles).Select(t => t.Page.Content).ToList();
        Assert.Equal(8, contents.Count);
        Assert.Equal(3, contents.OfType<BlankPageContent>().Count());
    }
}
