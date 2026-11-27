using PrintingTools.Core;
using PrintingTools.Core.Geometry;
using PrintingTools.Core.Rendering;
using Xunit;

namespace PrintingTools.Windows.Tests;

internal sealed class NullRenderService : IPrintRenderService
{
    public byte[] Pdf { get; init; } = Array.Empty<byte>();

    public byte[] Xps { get; init; } = Array.Empty<byte>();

    public bool CanRender(IPrintContent content) => true;

    public IReadOnlyList<PrintPreviewImage> RenderBitmaps(IReadOnlyList<PrintPage> pages, Vector targetDpi, CancellationToken cancellationToken = default) => Array.Empty<PrintPreviewImage>();

    public byte[] CreateXps(IReadOnlyList<PrintPage> pages, CancellationToken cancellationToken = default) => Xps;

    public byte[] CreatePdf(IReadOnlyList<PrintPage> pages, CancellationToken cancellationToken = default) => Pdf;
}

public class Win32AdapterRenderServiceTests
{
    [Fact]
    public void AdapterWithoutRenderServiceFailsWithTheDocumentedInvalidOperationException()
    {
        var adapter = new Win32PrintAdapter();
        var ex = Assert.Throws<InvalidOperationException>(() => adapter.RequireRenderService());
        Assert.Contains("IPrintRenderService", ex.Message);
    }

    [Fact]
    public void AdapterReturnsTheSuppliedRenderService()
    {
        var service = new NullRenderService();
        Assert.Same(service, new Win32PrintAdapter(service).RequireRenderService());
    }

    [Fact]
    public void FactoryCreatesAnAdapterOnlyOnWindows()
    {
        var factory = new Win32PrintAdapterFactory(new NullRenderService());
        Assert.Equal(OperatingSystem.IsWindows(), factory.IsSupported);
        if (OperatingSystem.IsWindows())
        {
            Assert.NotNull(factory.CreateAdapter());
        }
        else
        {
            Assert.Null(factory.CreateAdapter());
        }
    }

    private sealed class SimpleContent : IPrintContent
    {
        public Rect Bounds => new(0, 0, 100, 100);

        public PrintLayoutHints? LayoutHints => null;
    }

    private static IReadOnlyList<PrintPage> OnePage() =>
        new[] { new PrintPage(new SimpleContent(), PrintPageSettings.Default, false) };

    [Fact]
    public void ExportCreatesTheOutputDirectoryAndPicksTheFormatByExtension()
    {
        var root = Path.Combine(Path.GetTempPath(), "pt-win-" + Guid.NewGuid().ToString("N"));
        try
        {
            var service = new NullRenderService { Pdf = new byte[] { 1, 2, 3 }, Xps = new byte[] { 9, 9 } };

            var pdf = Win32PrintAdapter.ExportDocumentFile(service, OnePage(), Path.Combine(root, "new", "dir", "out.pdf"), CancellationToken.None);
            var xps = Win32PrintAdapter.ExportDocumentFile(service, OnePage(), Path.Combine(root, "new", "dir", "OUT.XPS"), CancellationToken.None);

            Assert.Equal(new byte[] { 1, 2, 3 }, File.ReadAllBytes(pdf));
            Assert.Equal(new byte[] { 9, 9 }, File.ReadAllBytes(xps));
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }

    [Fact]
    public void ExportOfAnEmptyDocumentFailsInsteadOfReportingSuccess()
    {
        var path = Path.Combine(Path.GetTempPath(), "pt-win-empty-" + Guid.NewGuid().ToString("N") + ".pdf");
        var ex = Assert.Throws<InvalidOperationException>(() =>
            Win32PrintAdapter.ExportDocumentFile(new NullRenderService(), OnePage(), path, CancellationToken.None));
        Assert.Contains("empty PDF", ex.Message);
        Assert.False(File.Exists(path));
    }
}
