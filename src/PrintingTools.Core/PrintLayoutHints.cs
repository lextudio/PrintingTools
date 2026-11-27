using PrintingTools.Core.Geometry;

namespace PrintingTools.Core;

/// <summary>
/// UI-framework-neutral hints that describe how a piece of content participates in printing. A UI layer (for
/// example the WPF layer, through attached properties) fills this in and exposes it from
/// <see cref="IPrintContent.LayoutHints"/>.
/// </summary>
public sealed class PrintLayoutHints
{
    /// <summary>Hints that leave every decision to the print options.</summary>
    public static PrintLayoutHints Default { get; } = new();

    /// <summary>Gets or sets whether the content may be printed at all.</summary>
    public bool IsPrintable { get; init; } = true;

    /// <summary>Gets or sets whether a page break follows this content.</summary>
    public bool IsPageBreakAfter { get; init; }

    /// <summary>Gets or sets the page margins in device-independent pixels, overriding the defaults.</summary>
    public Thickness? Margins { get; init; }

    /// <summary>Gets or sets the content scale, overriding the defaults.</summary>
    public double? Scale { get; init; }

    /// <summary>Gets or sets the target page size in device-independent pixels.</summary>
    public Size? TargetPageSize { get; init; }

    /// <summary>Gets or sets the sub-rectangle of the content to print.</summary>
    public Rect? SelectionBounds { get; init; }

    /// <summary>
    /// Creates <see cref="PrintPageSettings"/> from these hints, falling back to <paramref name="fallback"/> for
    /// every value the hints do not set.
    /// </summary>
    public PrintPageSettings CreateSettings(PrintPageSettings fallback)
    {
        ArgumentNullException.ThrowIfNull(fallback);
        if (Margins is null && Scale is null && TargetPageSize is null && SelectionBounds is null)
        {
            return fallback;
        }

        return new PrintPageSettings
        {
            Margins = Margins ?? fallback.Margins,
            Scale = Scale ?? fallback.Scale,
            TargetSize = TargetPageSize ?? fallback.TargetSize,
            SelectionBounds = SelectionBounds ?? fallback.SelectionBounds
        };
    }
}
