using System;
using System.Collections.Generic;
using System.Threading;
using PrintingTools.Core.Geometry;
using PrintingTools.Core.Pagination;

namespace PrintingTools.Core.Rendering;

/// <summary>
/// Provides reusable helpers for collecting paginated content and handing it to a renderer. Core never draws:
/// bitmaps and documents come from an <see cref="IPrintRenderService"/>.
/// UI frameworks with thread affinity must call these on the thread that owns the content (or marshal inside
/// their render service).
/// </summary>
public static class PrintRenderPipeline
{
    public static IReadOnlyList<PrintPage> CollectPages(PrintSession session, Vector targetDpi, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(session);

        var pages = session.Paginate(cancellationToken);
        if (pages.Count == 0)
        {
            return pages;
        }

        var laidOut = PrintPaginationUtilities.ApplyAdvancedLayout(pages, session.Options);
        var normalized = new List<PrintPage>(laidOut.Count);
        foreach (var page in laidOut)
        {
            cancellationToken.ThrowIfCancellationRequested();
            normalized.Add(NormalizePage(page, targetDpi));
        }

        return normalized;
    }

    /// <summary>
    /// Verifies that <paramref name="renderService"/> can draw every piece of content in <paramref name="pages"/>,
    /// including the pages nested inside N-up sheets and poster tiles, so unsupported content fails here with a
    /// clear message instead of deep inside a renderer. The service decides about composites too: its
    /// <see cref="IPrintRenderService.CanRender"/> must return <see langword="true"/> for the composite types it can draw.
    /// </summary>
    /// <exception cref="NotSupportedException">Some content is not supported by the service.</exception>
    public static void EnsureRenderable(IReadOnlyList<PrintPage> pages, IPrintRenderService renderService)
    {
        ArgumentNullException.ThrowIfNull(pages);
        ArgumentNullException.ThrowIfNull(renderService);

        foreach (var page in pages)
        {
            EnsureRenderable(page.Content, renderService);
        }
    }

    private static void EnsureRenderable(IPrintContent content, IPrintRenderService renderService)
    {
        if (!renderService.CanRender(content))
        {
            throw new NotSupportedException(
                $"The print render service {renderService.GetType().Name} cannot draw content of type {content.GetType().FullName}.");
        }

        switch (content)
        {
            case NUpSheetContent sheet:
                foreach (var tile in sheet.Tiles)
                {
                    EnsureRenderable(tile.Page.Content, renderService);
                }

                break;
            case PosterTileContent poster:
                EnsureRenderable(poster.SourcePage.Content, renderService);
                break;
        }
    }

    public static IReadOnlyList<PrintPreviewImage> RenderBitmaps(
        IReadOnlyList<PrintPage> pages,
        Vector targetDpi,
        IPrintRenderService renderService,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(pages);
        ArgumentNullException.ThrowIfNull(renderService);

        EnsureRenderable(pages, renderService);

        var normalized = new List<PrintPage>(pages.Count);
        foreach (var page in pages)
        {
            cancellationToken.ThrowIfCancellationRequested();
            normalized.Add(NormalizePage(page, targetDpi));
        }

        return renderService.RenderBitmaps(normalized, targetDpi, cancellationToken);
    }

    private static PrintPage NormalizePage(PrintPage page, Vector targetDpi)
    {
        var metrics = EnsureMetrics(page, targetDpi);
        if (ReferenceEquals(metrics, page.Metrics))
        {
            return page;
        }

        return new PrintPage(page.Content, page.Settings, page.IsPageBreakAfter, metrics);
    }

    private static PrintPageMetrics EnsureMetrics(PrintPage page, Vector targetDpi)
    {
        if (page.Metrics is { } metrics && NearlyEquals(metrics.Dpi, targetDpi))
        {
            return metrics;
        }

        return PrintPageMetrics.Create(page.Content, page.Settings, targetDpi);
    }

    private static bool NearlyEquals(Vector left, Vector right, double tolerance = 0.1)
    {
        return Math.Abs(left.X - right.X) <= tolerance && Math.Abs(left.Y - right.Y) <= tolerance;
    }
}
