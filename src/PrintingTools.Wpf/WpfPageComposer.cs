using System.Windows;
using System.Windows.Media;
using PrintingTools.Core;
using PrintingTools.Core.Geometry;
using CoreMatrix = PrintingTools.Core.Geometry.Matrix;
using Matrix = System.Windows.Media.Matrix;
using Rect = System.Windows.Rect;
using Size = System.Windows.Size;

namespace PrintingTools.Wpf;

/// <summary>Draws one <see cref="PrintPage"/> (in device-independent pixels, 1/96 inch) into a WPF drawing.</summary>
internal static class WpfPageComposer
{
    public static Size PageSize(PrintPage page) =>
        page.Metrics is { } m ? new Size(m.PageSize.Width, m.PageSize.Height) : new Size(page.Content.Bounds.Width, page.Content.Bounds.Height);

    public static DrawingVisual Compose(PrintPage page)
    {
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            var size = PageSize(page);
            dc.DrawRectangle(Brushes.White, null, new Rect(size));
            Draw(dc, page);
        }

        return visual;
    }

    private static void Draw(DrawingContext dc, PrintPage page)
    {
        switch (page.Content)
        {
            case BlankPageContent:
                return;
            case NUpSheetContent sheet:
                foreach (var tile in sheet.Tiles)
                {
                    dc.PushClip(new RectangleGeometry(ToWpf(tile.Bounds)));
                    dc.PushTransform(new TranslateTransform(tile.Bounds.X, tile.Bounds.Y));
                    // The tile's own metrics carry the shrink-to-fit scale; the source page's metrics would draw it full size.
                    Draw(dc, new PrintPage(tile.Page.Content, tile.Page.Settings, tile.Page.IsPageBreakAfter, tile.Metrics));
                    dc.Pop();
                    dc.Pop();
                }

                return;
            case PosterTileContent poster:
                dc.PushClip(new RectangleGeometry(ToWpf(poster.ContentClip)));
                dc.PushTransform(new MatrixTransform(ToWpf(CoreMatrix.CreateTranslation(poster.ContentClip.X, poster.ContentClip.Y))));
                // GetSourceTransform is applied first; the translate above is the caller-side step it documents.
                dc.PushTransform(new MatrixTransform(ToWpf(poster.GetSourceTransform())));
                DrawContent(dc, poster.SourcePage.Content);
                dc.Pop();
                dc.Pop();
                dc.Pop();
                return;
            default:
                if (page.Metrics is { } metrics)
                {
                    dc.PushClip(new RectangleGeometry(ToWpf(metrics.ContentRect)));
                    dc.PushTransform(new MatrixTransform(ToWpf(metrics.GetContentTransform())));
                    DrawContent(dc, page.Content);
                    dc.Pop();
                    dc.Pop();
                }
                else
                {
                    DrawContent(dc, page.Content);
                }

                return;
        }
    }

    private static void DrawContent(DrawingContext dc, IPrintContent content)
    {
        if (content is not WpfVisualContent { Visual: var visual })
        {
            throw new NotSupportedException($"{content.GetType().Name} is not WPF print content.");
        }

        var bounds = content.Bounds;
        var rect = new Rect(bounds.X, bounds.Y, bounds.Width, bounds.Height);
        if (rect.Width <= 0 || rect.Height <= 0)
        {
            return;
        }

        dc.DrawRectangle(
            new VisualBrush(visual)
            {
                Stretch = Stretch.None,
                ViewboxUnits = BrushMappingMode.Absolute,
                Viewbox = rect,
                ViewportUnits = BrushMappingMode.Absolute,
                Viewport = rect,
                AlignmentX = AlignmentX.Left,
                AlignmentY = AlignmentY.Top,
            },
            null,
            rect);
    }

    private static Rect ToWpf(PrintingTools.Core.Geometry.Rect r) => new(r.X, r.Y, r.Width, r.Height);

    private static Matrix ToWpf(CoreMatrix m) => new(m.M11, m.M12, m.M21, m.M22, m.M31, m.M32);
}
