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

    // ---- LibreWPF's managed System.Printing: capabilities, default ticket, merge and validate ------------------------

    private sealed class FakePrintAdapter : IPrintAdapter, IPrintDocumentSubmitter
    {
        public bool WithoutSizes { get; init; }

        /// <summary>What SubmitDocumentAsync last received: "printerId|format|jobName" and the document bytes.</summary>
        public static string LastSubmission { get; private set; } = "-";

        public static byte[] LastDocument { get; private set; } = Array.Empty<byte>();

        /// <summary>When set, the next SubmitDocumentAsync throws (a queue error) and the flag clears.</summary>
        public static bool FailNextSubmission { get; set; }

        public static void ResetSubmission()
        {
            LastSubmission = "-";
            LastDocument = Array.Empty<byte>();
        }

        public Task<SubmittedDocument> SubmitDocumentAsync(PrinterId printerId, byte[] document, string documentFormat, string jobName, PrintTicketModel? ticket = null, CancellationToken cancellationToken = default)
        {
            if (FailNextSubmission)
            {
                FailNextSubmission = false;
                throw new InvalidOperationException("queue error");
            }

            LastSubmission = $"{printerId.Value}|{documentFormat}|{jobName}";
            LastDocument = document;
            return Task.FromResult(new SubmittedDocument(42, Array.Empty<CapabilityWarning>()));
        }

        /// <summary>The page size the adapter last received in a ticket model, by name ("-" when none was passed).</summary>
        public static string LastRequestedSize { get; private set; } = "-";

        public static readonly PrintingTools.Core.PrintCapabilities NoSizes = new(
            Array.Empty<PageMediaSizeInfo>(),
            new[] { PrintingTools.Core.PageOrientation.Portrait },
            DuplexingSupport.None,
            new[] { ColorMode.Color },
            new[] { 1 });

        public static readonly PrintingTools.Core.PrintCapabilities Capabilities = new(
            new[]
            {
                new PageMediaSizeInfo(CommonPageMediaSizes.A4, isDefault: true),
                new PageMediaSizeInfo(CommonPageMediaSizes.Letter),
                new PageMediaSizeInfo(new PageMediaSize("A5", 420d, 595d)), // a keyword size outside Core's default list
            },
            new[] { PrintingTools.Core.PageOrientation.Portrait, PrintingTools.Core.PageOrientation.Landscape },
            DuplexingSupport.LongEdge,
            new[] { ColorMode.Color, ColorMode.Monochrome },
            new[] { 1, 2, 3, 4, 5 });

        public Task<IReadOnlyList<PrinterInfo>> GetPrintersAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<PrinterInfo>>(new[] { new PrinterInfo(new PrinterId("office"), "Office Laser", isDefault: true) });

        public Task<PrintingTools.Core.PrintCapabilities> GetCapabilitiesAsync(PrinterId printerId, PrintTicketModel? baseTicket = null, CancellationToken cancellationToken = default)
        {
            LastRequestedSize = baseTicket?.PageMediaSize.Name ?? "-";
            return Task.FromResult(WithoutSizes ? NoSizes : Capabilities);
        }

        public Task<PrintSession> CreateSessionAsync(PrintRequest request, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task PrintAsync(PrintSession session, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<PrintPreviewModel> CreatePreviewAsync(PrintSession session, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    /// <summary>An adapter that can list a queue but cannot submit documents (the Win32 adapter's position here).</summary>
    private sealed class PlainAdapter : IPrintAdapter
    {
        public Task<IReadOnlyList<PrinterInfo>> GetPrintersAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<PrinterInfo>>(new[] { new PrinterInfo(new PrinterId("plain"), "Plain", isDefault: true) });

        public Task<PrintingTools.Core.PrintCapabilities> GetCapabilitiesAsync(PrinterId printerId, PrintTicketModel? baseTicket = null, CancellationToken cancellationToken = default) =>
            Task.FromResult(FakePrintAdapter.Capabilities);

        public Task<PrintSession> CreateSessionAsync(PrintRequest request, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task PrintAsync(PrintSession session, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<PrintPreviewModel> CreatePreviewAsync(PrintSession session, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    private static System.Printing.PrintQueue FakeQueue(bool withoutSizes = false, IPrintAdapter? adapter = null)
    {
        // Every probe starts from a clean slate: the recorded submission is static, and a test that reads it after a silently
        // skipped submission must not pass on what an earlier test left behind.
        FakePrintAdapter.ResetSubmission();
        FakePrintAdapter.FailNextSubmission = false;
        typeof(System.Printing.LocalPrintServer).Assembly.GetType("System.Printing.PrintBackend", throwOnError: true)!
            .GetMethod("Use", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!
            .Invoke(null, new object?[] { adapter ?? new FakePrintAdapter { WithoutSizes = withoutSizes } });
        return new System.Printing.LocalPrintServer().DefaultPrintQueue;
    }

    /// <summary>"sizes;orientations;duplexing;colors;maxCopies" read back through the public PrintCapabilities API.</summary>
    public static string QueueCapabilities()
    {
        var c = FakeQueue().GetPrintCapabilities();
        return string.Join(";",
            string.Join(",", c.PageMediaSizeCapability.Select(m => m.PageMediaSizeName)),
            string.Join(",", c.PageOrientationCapability),
            string.Join(",", c.DuplexingCapability),
            string.Join(",", c.OutputColorCapability),
            c.MaxCopyCount);
    }

    /// <summary>"media;orientation;duplex;color;copies" of the queue's default ticket.</summary>
    public static string QueueDefaultTicket()
    {
        var t = FakeQueue().DefaultPrintTicket;
        return $"{t.PageMediaSize!.PageMediaSizeName};{t.PageOrientation};{t.Duplexing};{t.OutputColor};{t.CopyCount}";
    }

    /// <summary>
    /// Merging a delta that asks for what the queue cannot do (short-edge duplex, 9 copies) resolves those to supported values and
    /// reports a conflict; a supported delta merges cleanly. "conflict|media;orientation;duplex;color;copies" per case.
    /// </summary>
    public static string QueueMergeAndValidate()
    {
        var queue = FakeQueue();
        string Describe(System.Printing.ValidationResult r)
        {
            var t = r.ValidatedPrintTicket;
            return $"{r.ConflictStatus}|{t.PageMediaSize!.PageMediaSizeName};{t.PageOrientation};{t.Duplexing};{t.OutputColor};{t.CopyCount}";
        }

        var baseTicket = queue.DefaultPrintTicket;
        var unsupported = new System.Printing.PrintTicket
        {
            Duplexing = System.Printing.Duplexing.TwoSidedShortEdge,
            CopyCount = 9,
            OutputColor = System.Printing.OutputColor.Monochrome,
        };
        var supported = new System.Printing.PrintTicket
        {
            Duplexing = System.Printing.Duplexing.TwoSidedLongEdge,
            CopyCount = 3,
            PageOrientation = System.Printing.PageOrientation.Landscape,
            PageMediaSize = new System.Printing.PageMediaSize(System.Printing.PageMediaSizeName.NorthAmericaLetter),
        };
        var custom = new System.Printing.PrintTicket { PageMediaSize = new System.Printing.PageMediaSize(500, 700) }; // not a size the queue has
        var a5 = new System.Printing.PrintTicket { PageMediaSize = new System.Printing.PageMediaSize(System.Printing.PageMediaSizeName.ISOA5) };
        var a3 = new System.Printing.PrintTicket { PageMediaSize = new System.Printing.PageMediaSize(System.Printing.PageMediaSizeName.ISOA3) }; // named only, not on this queue
        return string.Join(";",
            Describe(queue.MergeAndValidatePrintTicket(baseTicket, unsupported)),
            Describe(queue.MergeAndValidatePrintTicket(baseTicket, supported)),
            Describe(queue.MergeAndValidatePrintTicket(null!, supported)), // a null base ticket means the queue's defaults
            Describe(queue.MergeAndValidatePrintTicket(baseTicket, custom)),
            Describe(queue.MergeAndValidatePrintTicket(baseTicket, a5)),
            Describe(queue.MergeAndValidatePrintTicket(baseTicket, a3)));
    }

    /// <summary>
    /// A queue that reports no page sizes: its default ticket and a validated ticket carry no page size (nothing validated one),
    /// and a null delta ticket is an error ("defaultHasSize;validatedHasSize;nullDelta").
    /// </summary>
    public static string QueueWithoutPageSizes()
    {
        var queue = FakeQueue(withoutSizes: true);
        var defaultHasSize = queue.DefaultPrintTicket.PageMediaSize is not null;
        var validated = queue.MergeAndValidatePrintTicket(queue.DefaultPrintTicket, new System.Printing.PrintTicket { CopyCount = 1 });
        var nullDelta = Kind(() => queue.MergeAndValidatePrintTicket(queue.DefaultPrintTicket, null!));
        return $"{defaultHasSize};{validated.ValidatedPrintTicket.PageMediaSize is not null};{nullDelta}";
    }

    /// <summary>
    /// A ticket that names a size the queue lacks (A3 by name only) must not reach the adapter as a bogus size: the adapter sees
    /// the queue's default ("A4"), and a ticket with a real size is passed through as that size ("A5").
    /// </summary>
    public static string AdapterNeverSeesAPlaceholderSize()
    {
        var queue = FakeQueue();
        queue.GetPrintCapabilities(new System.Printing.PrintTicket { PageMediaSize = new System.Printing.PageMediaSize(System.Printing.PageMediaSizeName.ISOA3) });
        var unknown = FakePrintAdapter.LastRequestedSize;
        queue.GetPrintCapabilities(new System.Printing.PrintTicket { PageMediaSize = new System.Printing.PageMediaSize(System.Printing.PageMediaSizeName.ISOA5) });
        return unknown + "|" + FakePrintAdapter.LastRequestedSize;
    }

    /// <summary>Capabilities queried with a ticket resolve its A5 size against the queue's own list: the capability set is the queue's.</summary>
    public static string QueueCapabilitiesWithTicket()
    {
        var queue = FakeQueue();
        var a5 = new System.Printing.PrintTicket { PageMediaSize = new System.Printing.PageMediaSize(System.Printing.PageMediaSizeName.ISOA5) };
        return string.Join(",", queue.GetPrintCapabilities(a5).PageMediaSizeCapability.Select(m => m.PageMediaSizeName));
    }

    // ---- XpsDocumentWriter to a queue: pages rendered to a PDF and submitted ---------------------------------------

    private static string Pdf(byte[] bytes) => System.Text.Encoding.Latin1.GetString(bytes);

    private static string MediaBoxes(string pdf) =>
        string.Join(",", System.Text.RegularExpressions.Regex.Matches(pdf, @"/MediaBox \[0 0 ([0-9.]+) ([0-9.]+)\]").Select(m => $"{m.Groups[1].Value}x{m.Groups[2].Value}"));

    private static System.Windows.Documents.FixedDocument TwoPageDocument()
    {
        var document = new System.Windows.Documents.FixedDocument();
        for (var i = 0; i < 2; i++)
        {
            var page = new System.Windows.Documents.FixedPage { Width = 200, Height = 100 };
            page.Children.Add(new System.Windows.Shapes.Rectangle { Width = 50, Height = 50, Fill = Brushes.Red });
            document.Pages.Add(new System.Windows.Documents.PageContent { Child = page });
        }

        return document;
    }

    /// <summary>
    /// A visual written to a queue becomes a one-page PDF on the queue's default page (A4 = 595x842 pt) submitted as
    /// "office|application/pdf|Document", and a second Write on the same writer is refused. "submission|pages|mediaBox|second".
    /// </summary>
    public static string QueueWriterVisual()
    {
        var queue = FakeQueue();
        var writer = System.Printing.PrintQueue.CreateXpsDocumentWriter(queue);
        writer.Write(Filled(Colors.Red, 50));
        var pdf = Pdf(FakePrintAdapter.LastDocument);
        return string.Join(";", FakePrintAdapter.LastSubmission, pdf.StartsWith("%PDF-1.4") ? System.Text.RegularExpressions.Regex.Match(pdf, "/Count (\\d+)").Groups[1].Value : "notpdf",
            MediaBoxes(pdf), Kind(() => writer.Write(Filled(Colors.Red, 50))));
    }

    /// <summary>A two-page FixedDocument keeps its own page size (200x100 DIPs = 150x75 pt) for both pages: "pages;mediaBoxes".</summary>
    public static string QueueWriterFixedDocument()
    {
        var queue = FakeQueue();
        System.Printing.PrintQueue.CreateXpsDocumentWriter(queue).Write(TwoPageDocument());
        var pdf = Pdf(FakePrintAdapter.LastDocument);
        return System.Text.RegularExpressions.Regex.Match(pdf, "/Count (\\d+)").Groups[1].Value + ";" + MediaBoxes(pdf);
    }

    /// <summary>The "R,G,B" of one pixel of the first (only) page image in a PDF written by RasterPdfWriter.</summary>
    private static string PdfPixel(byte[] pdf, int x, int y)
    {
        var text = System.Text.Encoding.Latin1.GetString(pdf);
        var width = int.Parse(System.Text.RegularExpressions.Regex.Match(text, @"/Subtype /Image /Width (\d+)").Groups[1].Value);
        var marker = System.Text.Encoding.Latin1.GetBytes(">>\nstream\n");
        int Find(byte[] data, byte[] pattern, int from)
        {
            for (var i = from; i <= data.Length - pattern.Length; i++)
            {
                if (data.AsSpan(i, pattern.Length).SequenceEqual(pattern))
                {
                    return i;
                }
            }

            return -1;
        }

        var content = Find(pdf, marker, 0);
        var image = Find(pdf, marker, content + 1);
        var start = image + marker.Length;
        var end = Find(pdf, System.Text.Encoding.Latin1.GetBytes("\nendstream"), start);
        using var inflate = new System.IO.Compression.ZLibStream(new MemoryStream(pdf, start, end - start), System.IO.Compression.CompressionMode.Decompress);
        var rgb = new byte[((y * width) + x) * 3 + 3];
        inflate.ReadExactly(rgb, 0, rgb.Length);
        var o = ((y * width) + x) * 3;
        return $"{rgb[o]},{rgb[o + 1]},{rgb[o + 2]}";
    }

    /// <summary>
    /// A red Border that was never measured or arranged (the usual PrintVisual shape) must still draw: its top-left pixel in the
    /// PDF is red and a pixel far outside it is white. "inside;outside".
    /// </summary>
    public static string QueueWriterLaysOutAnUnmeasuredElement()
    {
        var queue = FakeQueue();
        var border = new System.Windows.Controls.Border { Width = 100, Height = 100, Background = Brushes.Red };
        System.Printing.PrintQueue.CreateXpsDocumentWriter(queue).Write(border);
        var pdf = FakePrintAdapter.LastDocument;
        return PdfPixel(pdf, 50, 50) + ";" + PdfPixel(pdf, 1000, 1500);
    }

    /// <summary>A failed submission does not use the writer up: the retry works ("firstError/secondResult").</summary>
    public static string QueueWriterRetryAfterAFailedSubmission()
    {
        var queue = FakeQueue();
        FakePrintAdapter.ResetSubmission();
        FakePrintAdapter.FailNextSubmission = true;
        var writer = System.Printing.PrintQueue.CreateXpsDocumentWriter(queue);
        var visual = Filled(Colors.Red, 20);
        var first = Kind(() => writer.Write(visual));
        var nothingSentAfterTheFailure = FakePrintAdapter.LastSubmission == "-";
        var retry = Kind(() => writer.Write(visual));
        var delivered = FakePrintAdapter.LastSubmission + "," + MediaBoxes(Pdf(FakePrintAdapter.LastDocument)); // the retry really sent one A4 page
        var third = Kind(() => writer.Write(visual));
        return $"{first}/{nothingSentAfterTheFailure}/{retry}/{delivered}/{third}";
    }

    private sealed class EmptySizePaginator : System.Windows.Documents.DocumentPaginator
    {
        public override bool IsPageCountValid => true;

        public override int PageCount => 1;

        public override System.Windows.Size PageSize { get => new(0, 0); set { } }

        public override System.Windows.Documents.IDocumentPaginatorSource? Source => null;

        public override System.Windows.Documents.DocumentPage GetPage(int pageNumber) =>
            new(Filled(Colors.Red, 20), new System.Windows.Size(0, 0), Rect.Empty, Rect.Empty);
    }

    /// <summary>A page that reports a zero size is placed on the queue's default page, not written as a 0x0 page.</summary>
    public static string QueueWriterPageWithoutSize()
    {
        var queue = FakeQueue();
        System.Printing.PrintQueue.CreateXpsDocumentWriter(queue).Write(new EmptySizePaginator());
        return MediaBoxes(Pdf(FakePrintAdapter.LastDocument));
    }

    /// <summary>"backendWithoutSubmitter;withPrintTicket;nullQueue": refusals happen before anything is rendered or sent.</summary>
    public static string QueueWriterRefusals()
    {
        var plain = System.Printing.PrintQueue.CreateXpsDocumentWriter(FakeQueue(adapter: new PlainAdapter()));
        var withoutSubmitter = Kind(() => plain.Write(Filled(Colors.Red, 10)));

        FakePrintAdapter.ResetSubmission();
        var queue = FakeQueue();
        var ticketWriter = System.Printing.PrintQueue.CreateXpsDocumentWriter(queue);
        var withTicket = Kind(() => ticketWriter.Write(Filled(Colors.Red, 10), new System.Printing.PrintTicket()));
        var nothingSent = FakePrintAdapter.LastSubmission == "-";

        return $"{withoutSubmitter};{withTicket}/{nothingSent};{Kind(() => System.Printing.PrintQueue.CreateXpsDocumentWriter((System.Printing.PrintQueue)null!))}";
    }

    // ---- RenderTargetBitmap (LibreWPF's portable implementation) --------------------------------------------

    private static byte[] Pixels(System.Windows.Media.Imaging.BitmapSource bitmap)
    {
        var pixels = new byte[bitmap.PixelWidth * bitmap.PixelHeight * 4];
        bitmap.CopyPixels(pixels, bitmap.PixelWidth * 4, 0);
        return pixels;
    }

    private static string Px(byte[] pixels, int width, int x, int y)
    {
        var i = ((y * width) + x) * 4;
        return $"{pixels[i]},{pixels[i + 1]},{pixels[i + 2]},{pixels[i + 3]}";
    }

    private static DrawingVisual Filled(Color color, double size)
    {
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(new SolidColorBrush(color), null, new Rect(0, 0, size, size));
        }

        return visual;
    }

    /// <summary>
    /// "a|b|c|d" BGRA pixels: a = inside a 50x50 square rendered into 100x100 at 96 dpi, b = outside it (transparent),
    /// c = a 50x50 square rendered at 192 dpi covers the whole 100x100 bitmap, d = after Clear().
    /// </summary>
    public static string RenderTargetBitmapBasics()
    {
        var plain = new System.Windows.Media.Imaging.RenderTargetBitmap(100, 100, 96, 96, PixelFormats.Pbgra32);
        plain.Render(Filled(Colors.Red, 50));
        var p = Pixels(plain);

        var scaled = new System.Windows.Media.Imaging.RenderTargetBitmap(100, 100, 192, 192, PixelFormats.Pbgra32);
        scaled.Render(Filled(Colors.Red, 50));
        var s = Pixels(scaled);

        plain.Clear();
        var c = Pixels(plain);

        return string.Join("|", Px(p, 100, 25, 25), Px(p, 100, 75, 75), Px(s, 100, 90, 90), Px(c, 100, 25, 25));
    }

    /// <summary>
    /// Exact scale on each axis: a 40x40 logical square in a 101x101 bitmap at 144 dpi (1.5 px per unit) is exactly 60x60
    /// pixels, so pixel 59 is fully covered and pixel 60 is empty (a rounded-up logical size would blur that edge); with
    /// dpiX 96 and dpiY 192 a 50x50 logical square is 50 pixels wide and 100 tall.
    /// </summary>
    public static string RenderTargetBitmapScalesExactlyPerAxis()
    {
        var fractional = new System.Windows.Media.Imaging.RenderTargetBitmap(101, 101, 144, 144, PixelFormats.Pbgra32);
        fractional.Render(Filled(Colors.Red, 40));
        var f = Pixels(fractional);

        var anisotropic = new System.Windows.Media.Imaging.RenderTargetBitmap(100, 100, 96, 192, PixelFormats.Pbgra32);
        anisotropic.Render(Filled(Colors.Red, 50));
        var a = Pixels(anisotropic);

        return string.Join("|", Px(f, 101, 59, 10), Px(f, 101, 60, 10), Px(f, 101, 10, 59), Px(f, 101, 10, 60),
            Px(a, 100, 49, 99), Px(a, 100, 50, 50), Px(a, 100, 25, 99), Px(a, 100, 50, 99));
    }

    /// <summary>
    /// Repeated renders on the shared headless device stay independent: a red square, then a blue one on a new bitmap, then
    /// a bitmap of a visual that draws nothing must not show remnants of the earlier scenes.
    /// </summary>
    public static string RenderTargetBitmapRepeatedRendersAreIndependent()
    {
        string One(Visual visual)
        {
            var bitmap = new System.Windows.Media.Imaging.RenderTargetBitmap(20, 20, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(visual);
            return Px(Pixels(bitmap), 20, 10, 10);
        }

        var empty = new DrawingVisual();
        using (empty.RenderOpen())
        {
        }

        return string.Join("|", One(Filled(Colors.Red, 20)), One(Filled(Colors.Blue, 20)), One(empty));
    }

    /// <summary>Opaque red, then 50% blue rendered over it: the "over" operator on premultiplied BGRA.</summary>
    public static string RenderTargetBitmapComposites()
    {
        var bitmap = new System.Windows.Media.Imaging.RenderTargetBitmap(20, 20, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(Filled(Colors.Red, 20));
        bitmap.Render(Filled(Color.FromArgb(128, 0, 0, 255), 20));
        return Px(Pixels(bitmap), 20, 10, 10);
    }

    /// <summary>"cloneEqual|independent": a clone has the same pixels and is independent of the source afterwards.</summary>
    public static string RenderTargetBitmapClones()
    {
        var bitmap = new System.Windows.Media.Imaging.RenderTargetBitmap(10, 10, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(Filled(Colors.Red, 10));
        var clone = bitmap.Clone();
        var equal = Pixels(bitmap).SequenceEqual(Pixels(clone));
        bitmap.Clear();
        return $"{equal}|{Pixels(clone).Any(b => b != 0)}";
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
