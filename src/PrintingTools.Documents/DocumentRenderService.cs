using PrintingTools.Core;
using PrintingTools.Core.Geometry;
using PrintingTools.Core.Rendering;
using PrintingTools.Documents.Rendering;

namespace PrintingTools.Documents;

/// <summary>
/// <see cref="IPrintRenderService"/> for <see cref="ReportDocument"/> pages, including N-up, booklet and poster layouts. It
/// writes vector PDF and XPS without a UI framework or native code.
/// </summary>
public sealed class DocumentRenderService : IPrintRenderService
{
    /// <summary>Gets the title stored in the documents.</summary>
    public string? Title { get; init; }

    /// <inheritdoc/>
    public bool CanRender(IPrintContent content) =>
        content switch
        {
            DocumentPageContent or BlankPageContent => true,
            NUpSheetContent sheet => sheet.Tiles.All(t => CanRender(t.Page.Content)),
            PosterTileContent poster => CanRender(poster.SourcePage.Content),
            _ => false,
        };

    /// <summary>Not supported: there is no rasterizer here. Preview the PDF from <see cref="CreatePdf"/> instead.</summary>
    public IReadOnlyList<PrintPreviewImage> RenderBitmaps(IReadOnlyList<PrintPage> pages, Vector targetDpi, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException("DocumentRenderService creates PDF and XPS documents, not bitmaps. Set PrintOptions.PdfOutputPath to preview the output.");

    /// <inheritdoc/>
    public byte[] CreatePdf(IReadOnlyList<PrintPage> pages, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(pages);
        return pages.Count == 0 ? Array.Empty<byte>() : PdfWriter.Write(pages, Title, cancellationToken);
    }

    /// <inheritdoc/>
    public byte[] CreateXps(IReadOnlyList<PrintPage> pages, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(pages);
        return pages.Count == 0 ? Array.Empty<byte>() : XpsWriter.Write(pages, Title, cancellationToken);
    }
}
