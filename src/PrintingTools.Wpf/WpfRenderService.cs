using System.IO;
using System.IO.Packaging;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Xps.Packaging;
using PrintingTools.Core;
using PrintingTools.Core.Geometry;
using PrintingTools.Core.Rendering;
using Rect = System.Windows.Rect;
using Size = System.Windows.Size;
using Vector = PrintingTools.Core.Geometry.Vector;

namespace PrintingTools.Wpf;

/// <summary>
/// <see cref="IPrintRenderService"/> over WPF visuals: bitmaps through <see cref="RenderTargetBitmap"/>, XPS through the
/// package writer, PDF as a raster PDF (one image per page) so that printing works on queues that only take PDF.
/// </summary>
public sealed class WpfRenderService : IPrintRenderService
{
    private const double DipsPerInch = 96d;

    /// <summary>Resolution of the page images embedded in a PDF.</summary>
    public double PdfDpi { get; init; } = 200d;

    public bool CanRender(IPrintContent content) =>
        content switch
        {
            WpfVisualContent or BlankPageContent => true,
            NUpSheetContent sheet => sheet.Tiles.All(t => CanRender(t.Page.Content)),
            PosterTileContent poster => CanRender(poster.SourcePage.Content),
            _ => false,
        };

    public IReadOnlyList<PrintPreviewImage> RenderBitmaps(IReadOnlyList<PrintPage> pages, Vector targetDpi, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(pages);
        var images = new List<PrintPreviewImage>(pages.Count);
        foreach (var page in pages)
        {
            cancellationToken.ThrowIfCancellationRequested();
            images.Add(RenderPage(page, targetDpi.X > 0 ? targetDpi.X : DipsPerInch, targetDpi.Y > 0 ? targetDpi.Y : DipsPerInch));
        }

        return images;
    }

    public byte[] CreateXps(IReadOnlyList<PrintPage> pages, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(pages);
        var document = new FixedDocument();
        foreach (var page in pages)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var size = WpfPageComposer.PageSize(page);
            var fixedPage = new FixedPage { Width = size.Width, Height = size.Height, Background = Brushes.White };
            fixedPage.Children.Add(new PageVisualHost(WpfPageComposer.Compose(page), size));
            fixedPage.Measure(size);
            fixedPage.Arrange(new Rect(size));
            fixedPage.UpdateLayout();
            document.Pages.Add(new PageContent { Child = fixedPage });
        }

        using var stream = new MemoryStream();
        using (var package = Package.Open(stream, FileMode.Create, FileAccess.ReadWrite))
        using (var xps = new XpsDocument(package))
        {
            var writer = XpsDocument.CreateXpsDocumentWriter(xps);
            writer.Write(document);
        }

        return stream.ToArray();
    }

    public byte[] CreatePdf(IReadOnlyList<PrintPage> pages, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(pages);
        var writer = new RasterPdfWriter();
        foreach (var page in pages)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var size = WpfPageComposer.PageSize(page);
            var image = RenderPage(page, PdfDpi, PdfDpi);
            writer.AddPage(size.Width * 72d / DipsPerInch, size.Height * 72d / DipsPerInch, image.Size.Width, image.Size.Height, image.Pixels);
        }

        return writer.ToArray();
    }

    private static PrintPreviewImage RenderPage(PrintPage page, double dpiX, double dpiY)
    {
        var size = WpfPageComposer.PageSize(page);
        var width = Math.Max(1, (int)Math.Ceiling(size.Width * dpiX / DipsPerInch));
        var height = Math.Max(1, (int)Math.Ceiling(size.Height * dpiY / DipsPerInch));
        var bitmap = new RenderTargetBitmap(width, height, dpiX, dpiY, PixelFormats.Pbgra32);
        bitmap.Render(WpfPageComposer.Compose(page));

        var stride = width * 4;
        var pixels = new byte[stride * height];
        bitmap.CopyPixels(pixels, stride, 0);
        return new PrintPreviewImage(new PixelSize(width, height), pixels);
    }

    /// <summary>Hosts a prepared drawing inside a <see cref="FixedPage"/>.</summary>
    private sealed class PageVisualHost : FrameworkElement
    {
        private readonly Visual _visual;
        private readonly Size _size;

        public PageVisualHost(Visual visual, Size size)
        {
            _visual = visual;
            _size = size;
            AddVisualChild(visual);
        }

        protected override int VisualChildrenCount => 1;

        protected override Visual GetVisualChild(int index) => _visual;

        protected override Size MeasureOverride(Size availableSize) => _size;
    }
}
