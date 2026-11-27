using System.Windows;
using System.Windows.Media;
using PrintingTools.Core;
using PrintingTools.Core.Geometry;
using PrintingTools.Wpf;
using Rect = System.Windows.Rect;
using Vector = System.Windows.Vector;

namespace PrintingTools.Wpf.RuntimeProbe;

/// <summary>Entry points the test host calls by reflection; they return plain data only.</summary>
public static class Probe
{
    static Probe()
    {
        // LibreWPF's portable media backend: registers the geometry, text and document services real WPF code needs.
        // Looked up by name so that this assembly needs no compile-time reference to ProGPU.Wpf.
        Type.GetType("System.Windows.Media.ProGPU.ProGpuWpfNativeMediaServices, ProGPU.Wpf", throwOnError: true)!
            .GetMethod("Initialize")!.Invoke(null, null);
    }

    private static WpfVisualContent Square(Color color, double size = 100)
    {
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(new SolidColorBrush(color), null, new Rect(0, 0, size, size));
        }

        return new WpfVisualContent(visual);
    }

    private static PrintPage Page(IPrintContent content, double pageSize = 200)
    {
        var settings = new PrintPageSettings { TargetSize = new PrintingTools.Core.Geometry.Size(pageSize, pageSize), Margins = new PrintingTools.Core.Geometry.Thickness(0) };
        return new PrintPage(content, settings, false, PrintPageMetrics.Create(content, settings));
    }

    public static double ContentWidth() => Square(Colors.Red).Bounds.Width;

    /// <summary>Layout hints read back from attached properties: "printable;pageBreak;scale;selection".</summary>
    public static string Hints()
    {
        var visual = new DrawingVisual();
        PrintLayout.SetIsPrintable(visual, false);
        PrintLayout.SetIsPageBreakAfter(visual, true);
        PrintLayout.SetScale(visual, 0.5);
        PrintLayout.SetSelectionBounds(visual, new Rect(1, 2, 3, 4));
        var hints = new WpfVisualContent(visual).LayoutHints!;
        var s = hints.SelectionBounds!.Value;
        return $"{hints.IsPrintable};{hints.IsPageBreakAfter};{hints.Scale};{s.X},{s.Y},{s.Width},{s.Height}";
    }

    /// <summary>Selection bounds of a nested visual, which must come back in the root's coordinates.</summary>
    public static double[] NestedSelection()
    {
        var root = new ContainerVisual();
        var child = new DrawingVisual { Offset = new Vector(10, 20) };
        PrintLayout.SetSelectionBounds(child, new Rect(0, 0, 5, 6));
        root.Children.Add(child);

        var rect = new WpfVisualContent(root).EnumerateDescendantSelectionBounds().Single(r => r is not null)!.Value;
        return new[] { rect.X, rect.Y, rect.Width, rect.Height };
    }

    // ---- page composer: transform stacking, read back from the DrawingGroup tree --------------------------------

    private static double[] Flatten(PrintingTools.Core.Geometry.Matrix m) => new[] { m.M11, m.M12, m.M21, m.M22, m.M31, m.M32 };

    /// <summary>The accumulated transform of every VisualBrush rectangle in a composed page, 6 numbers each (row-vector order).</summary>
    private static List<double> BrushTransforms(PrintPage page)
    {
        var drawing = WpfPageComposer.Compose(page).Drawing;
        var found = new List<double>();
        Walk(drawing, System.Windows.Media.Matrix.Identity, found);
        return found;

        static void Walk(Drawing? node, System.Windows.Media.Matrix parent, List<double> into)
        {
            switch (node)
            {
                case DrawingGroup group:
                    // A child's own matrix applies first, then its parent's.
                    var local = group.Transform?.Value ?? System.Windows.Media.Matrix.Identity;
                    foreach (var child in group.Children)
                    {
                        Walk(child, local * parent, into);
                    }

                    break;
                case GeometryDrawing { Brush: VisualBrush } _:
                    into.AddRange(new[] { parent.M11, parent.M12, parent.M21, parent.M22, parent.OffsetX, parent.OffsetY });
                    break;
            }
        }
    }

    /// <summary>[expected 6][actual 6...]: a single page must draw its content with metrics.GetContentTransform().</summary>
    public static double[] SinglePageTransform()
    {
        var page = Page(Square(Colors.Red, 100), 300);
        return Flatten(page.Metrics!.GetContentTransform()).Concat(BrushTransforms(page)).ToArray();
    }

    /// <summary>[expected tile0 6][expected tile1 6][actual...]: each N-up tile is the tile metrics' content transform moved to the tile origin.</summary>
    public static double[] NUpTransforms()
    {
        var sheetSize = new PrintingTools.Core.Geometry.Size(400, 200);
        var tiles = new List<NUpTile>();
        var expected = new List<double>();
        for (var i = 0; i < 2; i++)
        {
            var source = Page(Square(i == 0 ? Colors.Red : Colors.Blue, 100), 200);
            var bounds = new PrintingTools.Core.Geometry.Rect(i * 200, 0, 200, 200);
            var settings = new PrintPageSettings { TargetSize = bounds.Size, Margins = new PrintingTools.Core.Geometry.Thickness(10), Scale = 0.5 };
            var tileMetrics = PrintPageMetrics.Create(source.Content, settings);
            tiles.Add(new NUpTile(source, tileMetrics, bounds));
            expected.AddRange(Flatten(tileMetrics.GetContentTransform() * PrintingTools.Core.Geometry.Matrix.CreateTranslation(bounds.X, bounds.Y)));
        }

        var sheet = new NUpSheetContent(sheetSize, tiles);
        var sheetSettings = new PrintPageSettings { TargetSize = sheetSize, Margins = new PrintingTools.Core.Geometry.Thickness(0) };
        var page = new PrintPage(sheet, sheetSettings, false, PrintPageMetrics.Create(sheet, sheetSettings));
        return expected.Concat(BrushTransforms(page)).ToArray();
    }

    /// <summary>[expected 6][actual 6...]: a poster tile is GetSourceTransform() then a translate to ContentClip's origin.</summary>
    public static double[] PosterTransform()
    {
        var source = Page(Square(Colors.Red, 400), 200);
        var poster = new PosterTileContent(source, source.Metrics!, row: 1, column: 0, rows: 2, columns: 2);
        var settings = new PrintPageSettings { TargetSize = new PrintingTools.Core.Geometry.Size(200, 200), Margins = new PrintingTools.Core.Geometry.Thickness(0) };
        var page = new PrintPage(poster, settings, false, PrintPageMetrics.Create(poster, settings));
        var expected = poster.GetSourceTransform() * PrintingTools.Core.Geometry.Matrix.CreateTranslation(poster.ContentClip.X, poster.ContentClip.Y);
        return Flatten(expected).Concat(BrushTransforms(page)).ToArray();
    }

    public static byte[] Pdf(int pages) =>
        new WpfRenderService { PdfDpi = 96 }.CreatePdf(Enumerable.Range(0, pages).Select(_ => Page(Square(Colors.Red))).ToList());

    /// <summary>Width, height and BGRA pixels of one rendered page.</summary>
    public static Tuple<int, int, byte[]> Bitmap()
    {
        var image = new WpfRenderService().RenderBitmaps(new[] { Page(Square(Colors.Red)) }, new PrintingTools.Core.Geometry.Vector(96, 96)).Single();
        return Tuple.Create(image.Size.Width, image.Size.Height, image.Pixels);
    }

    private static string Kind(Action action)
    {
        try
        {
            action();
            return "none";
        }
        catch (Exception ex)
        {
            return ex.GetType().Name;
        }
    }

    /// <summary>Behaviour of LibreWPF's managed XpsDocumentWriter: "firstWrite;secondWrite;withPrintTicket".</summary>
    public static string XpsWriterBehaviour()
    {
        string Run(Func<System.Windows.Xps.XpsDocumentWriter, Action> second, bool writeFirst)
        {
            using var stream = new MemoryStream();
            using var package = System.IO.Packaging.Package.Open(stream, FileMode.Create, FileAccess.ReadWrite);
            using var xps = new System.Windows.Xps.Packaging.XpsDocument(package);
            var writer = System.Windows.Xps.Packaging.XpsDocument.CreateXpsDocumentWriter(xps);
            var visual = Square(Colors.Red).Visual;
            var first = writeFirst ? Kind(() => writer.Write(visual)) : "-";
            return first + "/" + Kind(second(writer));
        }

        var visual2 = Square(Colors.Red).Visual;
        return string.Join(";",
            Run(w => () => w.Write(visual2), writeFirst: true),
            Run(w => () => w.Write(visual2, new System.Printing.PrintTicket()), writeFirst: false));
    }

    public static string[] ListZip(byte[] zip)
    {
        using var archive = new System.IO.Compression.ZipArchive(new MemoryStream(zip));
        return archive.Entries.Select(e => e.FullName).ToArray();
    }

    public static byte[] Xps() => new WpfRenderService().CreateXps(new[] { Page(Square(Colors.Red)) });
}
