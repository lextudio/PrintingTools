using System;
using System.Collections.Generic;
using PrintingTools.Core.Geometry;

namespace PrintingTools.Core;

/// <summary>
/// One piece of printable content: a visual tree, a document page, a bitmap, or one of the composites that
/// pagination builds (N-up sheets, poster tiles). Core never draws content; it only measures and arranges it.
/// A renderer (see <see cref="Rendering.IPrintRenderService"/>) draws the content types it understands.
/// </summary>
public interface IPrintContent
{
    /// <summary>Gets the size of the content in device-independent pixels, positioned at its own origin.</summary>
    Rect Bounds { get; }

    /// <summary>Gets layout hints for this content, or <see langword="null"/> when there are none.</summary>
    PrintLayoutHints? LayoutHints { get; }
}

/// <summary>
/// Optional capability of <see cref="IPrintContent"/>: reports metadata about the elements it is made of so
/// pagination and diagnostics can reason about them without knowing the UI framework.
/// </summary>
public interface IPrintContentInspector
{
    /// <summary>Collects metadata for the content's element tree.</summary>
    IReadOnlyList<Rendering.VisualRenderMetadata> CollectRenderMetadata();

    /// <summary>
    /// Enumerates the selection bounds declared by the content's descendants (for example through
    /// <see cref="PrintLayoutHints.SelectionBounds"/> on child elements), in the content's own coordinates.
    /// </summary>
    IEnumerable<Rect?> EnumerateDescendantSelectionBounds();
}

/// <summary>A tile of an N-up sheet: the source page, its metrics, and where it lands on the sheet.</summary>
public readonly record struct NUpTile(PrintPage Page, PrintPageMetrics Metrics, Rect Bounds);

/// <summary>
/// An N-up sheet: several source pages scaled onto one output page. The renderer draws every tile, clipped to
/// <see cref="NUpTile.Bounds"/>, on a white sheet of <see cref="SheetSize"/>.
/// </summary>
public sealed class NUpSheetContent : IPrintContent
{
    public NUpSheetContent(Size sheetSize, IReadOnlyList<NUpTile> tiles)
    {
        ArgumentNullException.ThrowIfNull(tiles);
        SheetSize = sheetSize;
        Tiles = tiles;
    }

    public Size SheetSize { get; }

    public IReadOnlyList<NUpTile> Tiles { get; }

    public Rect Bounds => new(SheetSize);

    public PrintLayoutHints? LayoutHints => null;
}

/// <summary>
/// One tile of a poster layout: a window onto a source page that is enlarged by the poster's row/column count. The
/// proportions are kept only when the rows and columns are equal, as they are in the grids pagination creates.
/// <see cref="GetSourceTransform"/> returns the transform a renderer applies before drawing the source page.
/// </summary>
public sealed class PosterTileContent : IPrintContent
{
    public PosterTileContent(PrintPage sourcePage, PrintPageMetrics sourceMetrics, int row, int column, int rows, int columns)
    {
        SourcePage = sourcePage ?? throw new ArgumentNullException(nameof(sourcePage));
        SourceMetrics = sourceMetrics ?? throw new ArgumentNullException(nameof(sourceMetrics));
        Row = row;
        Column = column;
        Rows = Math.Max(1, rows);
        Columns = Math.Max(1, columns);
    }

    public PrintPage SourcePage { get; }

    public PrintPageMetrics SourceMetrics { get; }

    public int Row { get; }

    public int Column { get; }

    public int Rows { get; }

    public int Columns { get; }

    public Rect Bounds => new(SourceMetrics.PageSize);

    public PrintLayoutHints? LayoutHints => null;

    /// <summary>Gets the clip, in sheet coordinates, that the enlarged source content is limited to.</summary>
    public Rect ContentClip => SourceMetrics.ContentRect;

    /// <summary>
    /// Gets the transform that maps the source page's content into <see cref="ContentClip"/>-relative coordinates:
    /// shift the tile's window to the origin, then scale by the poster factor.
    /// </summary>
    public Matrix GetSourceTransform()
    {
        var contentRect = SourceMetrics.ContentRect;
        var baseScale = SourceMetrics.ContentScale <= 0 ? 1d : SourceMetrics.ContentScale;
        var tileWidthVisual = contentRect.Width / baseScale / Columns;
        var tileHeightVisual = contentRect.Height / baseScale / Rows;

        var offsetX = SourceMetrics.ContentOffset.X + Column * tileWidthVisual;
        var offsetY = SourceMetrics.ContentOffset.Y + Row * tileHeightVisual;

        // Row-vector order, first applied on the left: move the content's own bounds to the origin, shift the
        // tile's window to the origin, then enlarge by the poster factor. The caller then translates the result
        // to ContentClip.TopLeft and clips to ContentClip (the same stack a drawing context builds with nested
        // PushTransform calls).
        return Matrix.CreateTranslation(-SourceMetrics.VisualBounds.X, -SourceMetrics.VisualBounds.Y)
               * Matrix.CreateTranslation(-offsetX, -offsetY)
               * Matrix.CreateScale(baseScale * Columns, baseScale * Rows);
    }
}

/// <summary>An empty white page, used to pad booklet and N-up sequences.</summary>
public sealed class BlankPageContent : IPrintContent
{
    public BlankPageContent(Size size) => Size = size;

    public Size Size { get; }

    public Rect Bounds => new(Size);

    public PrintLayoutHints? LayoutHints => null;
}
