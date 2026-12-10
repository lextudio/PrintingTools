using PrintingTools.Core;
using PrintingTools.Core.Geometry;
using PrintingTools.Documents.Fonts;

namespace PrintingTools.Documents;

/// <summary>One laid-out page of a <see cref="ReportDocument"/>, drawn by <see cref="DocumentRenderService"/>.</summary>
public sealed class DocumentPageContent : IPrintContent
{
    internal DocumentPageContent(Size pageSize, IReadOnlyList<DrawCommand> commands)
    {
        Bounds = new Rect(pageSize);
        Commands = commands;
        // The margins are already part of the page, so the print options must not add their own.
        LayoutHints = new PrintLayoutHints { IsPageBreakAfter = true, Margins = new Thickness(0), TargetPageSize = pageSize };
    }

    /// <inheritdoc/>
    public Rect Bounds { get; }

    /// <inheritdoc/>
    public PrintLayoutHints LayoutHints { get; }

    internal IReadOnlyList<DrawCommand> Commands { get; }
}

// Everything is in device-independent pixels (1/96 inch) with the origin at the top left, like the rest of the print model.
internal abstract record DrawCommand;

internal sealed record RectangleCommand(Rect Bounds, DocumentColor Color) : DrawCommand;

internal sealed record ImageCommand(Rect Bounds, DocumentImage Image) : DrawCommand;

/// <summary>Glyphs of one font on one baseline; <paramref name="Baseline"/> is where the first glyph starts.</summary>
internal sealed record TextCommand(Point Baseline, OpenTypeFont Font, double EmSize, DocumentColor Color, IReadOnlyList<GlyphRef> Glyphs) : DrawCommand;

internal readonly record struct GlyphRef(int Glyph, System.Text.Rune Rune);
