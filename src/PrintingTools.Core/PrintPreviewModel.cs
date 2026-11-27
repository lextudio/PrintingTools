using System;
using System.Collections.Generic;
using System.Threading;
using PrintingTools.Core.Geometry;
using PrintingTools.Core.Rendering;

namespace PrintingTools.Core;

public sealed class PrintPreviewModel : IDisposable
{
    private bool _disposed;

    public PrintPreviewModel(IReadOnlyList<PrintPage> pages, IReadOnlyList<PrintPreviewImage>? images = null, byte[]? vectorDocument = null)
    {
        Pages = pages ?? throw new ArgumentNullException(nameof(pages));
        Images = images ?? Array.Empty<PrintPreviewImage>();
        VectorDocument = vectorDocument;
    }

    public IReadOnlyList<PrintPage> Pages { get; }

    public IReadOnlyList<PrintPreviewImage> Images { get; }

    public byte[]? VectorDocument { get; }

    public static PrintPreviewModel Create(
        PrintSession session,
        Vector targetDpi,
        bool includeBitmaps,
        bool includeVectorDocument,
        IPrintRenderService? renderService = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(session);

        var pages = PrintRenderPipeline.CollectPages(session, targetDpi, cancellationToken);
        IReadOnlyList<PrintPreviewImage>? images = null;
        if (includeBitmaps)
        {
            var service = renderService ?? throw new ArgumentNullException(nameof(renderService), "Rendering bitmaps requires an IPrintRenderService.");
            images = PrintRenderPipeline.RenderBitmaps(pages, targetDpi, service, cancellationToken);
        }

        byte[]? vectorDocument = null;
        if (includeVectorDocument)
        {
            var service = renderService ?? throw new ArgumentNullException(nameof(renderService), "Creating a vector document requires an IPrintRenderService.");
            PrintRenderPipeline.EnsureRenderable(pages, service);
            var bytes = pages.Count == 0 ? Array.Empty<byte>() : service.CreatePdf(pages, cancellationToken);
            vectorDocument = bytes.Length == 0 ? null : bytes;
        }

        return new PrintPreviewModel(pages, images, vectorDocument);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
    }
}
