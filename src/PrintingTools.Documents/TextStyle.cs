namespace PrintingTools.Documents;

/// <summary>An opaque sRGB colour.</summary>
public readonly record struct DocumentColor(byte R, byte G, byte B)
{
    public static DocumentColor Black => default;

    public static DocumentColor Gray => new(96, 96, 96);
}

/// <summary>Where text and images sit between the left and right edge available to them.</summary>
public enum HorizontalAlignment
{
    Left,
    Center,
    Right,
}

/// <summary>How a piece of text looks. Use <c>with</c> to derive variations.</summary>
public sealed record TextStyle
{
    /// <summary>11-point black text aligned to the left.</summary>
    public static TextStyle Default { get; } = new();

    /// <summary>Gets the font size in points.</summary>
    public double Size { get; init; } = 11;

    public bool Bold { get; init; }

    public DocumentColor Color { get; init; } = DocumentColor.Black;

    public HorizontalAlignment Alignment { get; init; }

    /// <summary>Gets the line height as a multiple of the font's own.</summary>
    public double LineSpacing { get; init; } = 1.15;

    /// <summary>Gets the space after the text in points.</summary>
    public double SpaceAfter { get; init; } = 6;

    /// <summary>Gets the fonts for this text; the document's fonts when null.</summary>
    public FontSet? Fonts { get; init; }
}

/// <summary>A column of a table.</summary>
/// <param name="Header">The heading, repeated on every page the table continues on.</param>
/// <param name="Width">The share of the page width relative to the other columns.</param>
/// <param name="Alignment">The alignment of the heading and the cells.</param>
public sealed record TableColumn(string Header, double Width = 1, HorizontalAlignment Alignment = HorizontalAlignment.Left);
