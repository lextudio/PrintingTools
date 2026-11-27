using PrintingTools.Core.Geometry;
using PrintingTools.Core.Rendering;
using Xunit;

namespace PrintingTools.Core.Tests;

internal sealed class FakeRenderService : IPrintRenderService
{
    public int BitmapCalls { get; private set; }

    public int PdfCalls { get; private set; }

    public bool CanRender(IPrintContent content) =>
        content is StubContent or BlankPageContent or NUpSheetContent or PosterTileContent;

    public IReadOnlyList<PrintPreviewImage> RenderBitmaps(IReadOnlyList<PrintPage> pages, Vector targetDpi, CancellationToken cancellationToken = default)
    {
        BitmapCalls++;
        return pages.Select(p => new PrintPreviewImage(
            p.Metrics!.PagePixelSize,
            new byte[p.Metrics.PagePixelSize.Width * p.Metrics.PagePixelSize.Height * 4])).ToList();
    }

    public byte[] CreateXps(IReadOnlyList<PrintPage> pages, CancellationToken cancellationToken = default) => new byte[] { 1 };

    public byte[] CreatePdf(IReadOnlyList<PrintPage> pages, CancellationToken cancellationToken = default)
    {
        PdfCalls++;
        return new byte[] { 0x25, 0x50, 0x44, 0x46 };
    }
}

public class PreviewRenderingTests
{
    private static PrintSession SessionWithOnePage() =>
        new PrintSessionBuilder().AddContent(new StubContent(200, 100)).Build();

    [Fact]
    public void PreviewUsesTheRenderServiceForBitmapsAndPdfAtTheRequestedDpi()
    {
        var service = new FakeRenderService();
        using var preview = PrintPreviewModel.Create(
            SessionWithOnePage(), new Vector(192, 192), includeBitmaps: true, includeVectorDocument: true, service);

        var image = Assert.Single(preview.Images);
        // Page setup replaces the content size with the default 8.5 x 11 in paper: 816 x 1056 DIP, doubled at 192 dpi.
        Assert.Equal(new PixelSize(1632, 2112), image.Size);
        Assert.Equal(new byte[] { 0x25, 0x50, 0x44, 0x46 }, preview.VectorDocument);
        Assert.Equal(1, service.BitmapCalls);
        Assert.Equal(1, service.PdfCalls);
    }

    [Fact]
    public void PreviewWithoutRendererOutputNeedsNoRenderService()
    {
        using var preview = PrintPreviewModel.Create(
            SessionWithOnePage(), new Vector(96, 96), includeBitmaps: false, includeVectorDocument: false);
        Assert.Empty(preview.Images);
        Assert.Null(preview.VectorDocument);
        Assert.Single(preview.Pages);
    }

    [Fact]
    public void RequestingBitmapsOrPdfWithoutAServiceFailsClearly()
    {
        Assert.Throws<ArgumentNullException>(() => PrintPreviewModel.Create(
            SessionWithOnePage(), new Vector(96, 96), includeBitmaps: true, includeVectorDocument: false));
        Assert.Throws<ArgumentNullException>(() => PrintPreviewModel.Create(
            SessionWithOnePage(), new Vector(96, 96), includeBitmaps: false, includeVectorDocument: true));
    }

    [Fact]
    public void PreviewImageRejectsATooSmallPixelBuffer()
    {
        Assert.Throws<ArgumentException>(() => new PrintPreviewImage(new PixelSize(10, 10), new byte[10]));
    }

    [Fact]
    public void OptionsCloneKeepsTheRenderService()
    {
        var service = new FakeRenderService();
        var options = new PrintingToolsOptions { RenderService = service };
        Assert.Same(service, options.Clone().RenderService);
    }

    private sealed class ForeignContent : IPrintContent
    {
        public Rect Bounds => new(0, 0, 10, 10);

        public PrintLayoutHints? LayoutHints => null;
    }

    [Fact]
    public void UnsupportedContentIsRejectedBeforeAnyRendering()
    {
        var service = new FakeRenderService();
        var session = new PrintSessionBuilder().AddContent(new ForeignContent()).Build();

        var ex = Assert.Throws<NotSupportedException>(() => PrintPreviewModel.Create(
            session, new Vector(96, 96), includeBitmaps: true, includeVectorDocument: false, service));

        Assert.Contains(nameof(ForeignContent), ex.Message);
        Assert.Equal(0, service.BitmapCalls);
        Assert.Throws<NotSupportedException>(() => PrintPreviewModel.Create(
            session, new Vector(96, 96), includeBitmaps: false, includeVectorDocument: true, service));
        Assert.Equal(0, service.PdfCalls);
    }

    [Fact]
    public void EnsureRenderableLooksInsideNUpSheetsAndPosterTiles()
    {
        var service = new FakeRenderService();
        var foreignPage = new PrintPage(new ForeignContent(), PrintPageSettings.Default, false);
        var metrics = PrintPageMetrics.Create(foreignPage.Content, foreignPage.Settings);

        var nup = new NUpSheetContent(new Size(100, 100), new[] { new NUpTile(foreignPage, metrics, new Rect(0, 0, 50, 50)) });
        var poster = new PosterTileContent(foreignPage, metrics, 0, 0, 1, 1);

        Assert.Throws<NotSupportedException>(() => PrintRenderPipeline.EnsureRenderable(
            new[] { new PrintPage(nup, PrintPageSettings.Default, false) }, service));
        Assert.Throws<NotSupportedException>(() => PrintRenderPipeline.EnsureRenderable(
            new[] { new PrintPage(poster, PrintPageSettings.Default, false) }, service));

        var supported = new PrintPage(new StubContent(10, 10), PrintPageSettings.Default, false);
        PrintRenderPipeline.EnsureRenderable(new[] { supported, new PrintPage(new BlankPageContent(new Size(5, 5)), PrintPageSettings.Default, false) }, service);
    }
}
