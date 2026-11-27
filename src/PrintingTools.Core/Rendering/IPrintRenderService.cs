using System.Collections.Generic;
using System.Threading;
using PrintingTools.Core.Geometry;

namespace PrintingTools.Core.Rendering;

/// <summary>A rendered page raster: premultiplied BGRA pixels, row stride = width * 4.</summary>
public sealed class PrintPreviewImage
{
    public PrintPreviewImage(PixelSize size, byte[] pixels)
    {
        ArgumentNullException.ThrowIfNull(pixels);
        if (pixels.Length < checked(size.Width * size.Height * 4))
        {
            throw new ArgumentException("Pixel buffer is smaller than size.Width * size.Height * 4.", nameof(pixels));
        }

        Size = size;
        Pixels = pixels;
    }

    public PixelSize Size { get; }

    public byte[] Pixels { get; }
}

/// <summary>
/// Draws <see cref="PrintPage"/> content. Core is UI-framework neutral, so the UI layer (for example the WPF
/// layer) supplies the implementation through <see cref="PrintingToolsOptions"/>.
/// </summary>
public interface IPrintRenderService
{
    /// <summary>Returns <see langword="true"/> when the service can draw <paramref name="content"/>.</summary>
    bool CanRender(IPrintContent content);

    /// <summary>Renders each page to a bitmap at the metrics' DPI.</summary>
    IReadOnlyList<PrintPreviewImage> RenderBitmaps(IReadOnlyList<PrintPage> pages, Vector targetDpi, CancellationToken cancellationToken = default);

    /// <summary>Creates an XPS package (OPC zip) for the pages, or an empty array when not supported.</summary>
    byte[] CreateXps(IReadOnlyList<PrintPage> pages, CancellationToken cancellationToken = default);

    /// <summary>Creates a PDF document for the pages, or an empty array when not supported.</summary>
    byte[] CreatePdf(IReadOnlyList<PrintPage> pages, CancellationToken cancellationToken = default);
}
