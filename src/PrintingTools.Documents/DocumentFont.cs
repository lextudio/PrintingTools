using PrintingTools.Documents.Fonts;

namespace PrintingTools.Documents;

/// <summary>A TrueType or OpenType font that can be embedded in a document.</summary>
public sealed class DocumentFont
{
    internal DocumentFont(OpenTypeFont font) => Font = font;

    /// <summary>Gets the PostScript name of the font.</summary>
    public string Name => Font.Name;

    internal OpenTypeFont Font { get; }

    /// <summary>Loads a font file (<c>.ttf</c>, <c>.otf</c>, or one face of a <c>.ttc</c>/<c>.otc</c> collection).</summary>
    /// <exception cref="NotSupportedException">The file is not such a font, or its licence bits forbid embedding.</exception>
    /// <exception cref="InvalidDataException">The font is damaged.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The file has no face <paramref name="faceIndex"/>.</exception>
    public static DocumentFont FromFile(string path, int faceIndex = 0)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        using var stream = File.OpenRead(path);
        return Create(stream, faceIndex, path);
    }

    /// <summary>Loads a font from memory, for example from an embedded resource of an app that runs in a container.</summary>
    /// <inheritdoc cref="FromFile" path="/exception"/>
    public static DocumentFont FromBytes(byte[] font, int faceIndex = 0)
    {
        ArgumentNullException.ThrowIfNull(font);
        using var stream = new MemoryStream(font, writable: false);
        return Create(stream, faceIndex, "in-memory font");
    }

    private static DocumentFont Create(Stream stream, int faceIndex, string source)
    {
        var font = OpenTypeFont.Load(stream, faceIndex, source);
        return font.EmbeddingRestricted
            ? throw new NotSupportedException($"The licence of the font '{font.Name}' does not allow embedding it in a document.")
            : new DocumentFont(font);
    }
}
