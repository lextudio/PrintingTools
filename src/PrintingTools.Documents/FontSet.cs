using PrintingTools.Core;

namespace PrintingTools.Documents;

/// <summary>
/// The fonts text is set in. Every character uses the first font that has it, so a Latin font can be followed by fonts for
/// Chinese, Japanese or Korean. Fonts are loaded when a character first needs them.
/// </summary>
public sealed class FontSet
{
    // File names, best first. A collection lists the face to use: 2 is Simplified Chinese in the Noto/Source Han CJK files.
    private static readonly (string File, int Face)[] SansFiles =
    {
        ("Arial.ttf", 0), ("segoeui.ttf", 0), ("LiberationSans-Regular.ttf", 0), ("DejaVuSans.ttf", 0), ("NotoSans-Regular.ttf", 0),
    };

    private static readonly (string File, int Face)[] SansBoldFiles =
    {
        ("Arial Bold.ttf", 0), ("arialbd.ttf", 0), ("segoeuib.ttf", 0), ("LiberationSans-Bold.ttf", 0), ("DejaVuSans-Bold.ttf", 0),
        ("NotoSans-Bold.ttf", 0),
    };

    private static readonly (string File, int Face)[] MonospaceFiles =
    {
        ("Courier New.ttf", 0), ("consola.ttf", 0), ("cour.ttf", 0), ("LiberationMono-Regular.ttf", 0), ("DejaVuSansMono.ttf", 0),
        ("NotoSansMono-Regular.ttf", 0),
    };

    private static readonly (string File, int Face)[] MonospaceBoldFiles =
    {
        ("Courier New Bold.ttf", 0), ("consolab.ttf", 0), ("courbd.ttf", 0), ("LiberationMono-Bold.ttf", 0), ("DejaVuSansMono-Bold.ttf", 0),
        ("NotoSansMono-Bold.ttf", 0),
    };

    private static readonly (string File, int Face)[] FallbackFiles =
    {
        ("STHeiti Light.ttc", 0), ("Hiragino Sans GB.ttc", 0), ("msyh.ttc", 0), ("simsun.ttc", 0),
        ("NotoSansCJK-Regular.ttc", 2), ("NotoSansCJKsc-Regular.otf", 0), ("NotoSansSC-Regular.otf", 0), ("NotoSansSC-Regular.ttf", 0),
        ("SourceHanSansSC-Regular.otf", 0), ("wqy-microhei.ttc", 0), ("wqy-zenhei.ttc", 0), ("DroidSansFallbackFull.ttf", 0),
        ("malgun.ttf", 0), ("msgothic.ttc", 0), ("Arial Unicode.ttf", 0), ("DejaVuSans.ttf", 0),
    };

    private static readonly (string File, int Face)[] FallbackBoldFiles =
    {
        ("STHeiti Medium.ttc", 0), ("msyhbd.ttc", 0), ("NotoSansCJK-Bold.ttc", 2), ("NotoSansCJKsc-Bold.otf", 0),
        ("SourceHanSansSC-Bold.otf", 0), ("malgunbd.ttf", 0),
    };

    private static readonly Lazy<Dictionary<string, string>> SystemFiles = new(FindSystemFiles);
    private static readonly Lazy<FontSet> LazyDefault = new(() => FromSystem(SansFiles, SansBoldFiles));
    private static readonly Lazy<FontSet> LazyMonospace = new(() => FromSystem(MonospaceFiles, MonospaceBoldFiles));

    private readonly List<Lazy<DocumentFont?>> _regular;
    private readonly List<Lazy<DocumentFont?>> _bold;

    /// <param name="regular">The font for normal text.</param>
    /// <param name="bold">The font for bold text; without one bold text uses <paramref name="regular"/>.</param>
    /// <param name="fallbacks">Fonts for characters the others do not have, best first.</param>
    public FontSet(DocumentFont regular, DocumentFont? bold = null, IEnumerable<DocumentFont>? fallbacks = null)
    {
        ArgumentNullException.ThrowIfNull(regular);
        _regular = new List<Lazy<DocumentFont?>> { new(regular) };
        _regular.AddRange((fallbacks ?? Array.Empty<DocumentFont>()).Select(f => new Lazy<DocumentFont?>(f)));
        _bold = bold is null ? new List<Lazy<DocumentFont?>>() : new List<Lazy<DocumentFont?>> { new(bold) };
        Primary = regular;
    }

    private FontSet(List<Lazy<DocumentFont?>> regular, List<Lazy<DocumentFont?>> bold)
    {
        _regular = regular;
        _bold = bold;
        Primary = regular.Select(f => f.Value).FirstOrDefault(f => f is not null)
                  ?? throw new InvalidOperationException(
                      "No usable font was found on this system. Install one (for example the fonts-dejavu or fonts-liberation package) "
                      + "or pass a FontSet made from DocumentFont.FromFile or DocumentFont.FromBytes.");
    }

    /// <summary>Gets a proportional sans-serif set made of well-known installed fonts, with CJK fallbacks when present.</summary>
    /// <exception cref="InvalidOperationException">No usable font is installed, which is common in minimal containers.</exception>
    public static FontSet Default => LazyDefault.Value;

    /// <summary>Gets a fixed-width set made of well-known installed fonts, for source code and console output.</summary>
    /// <inheritdoc cref="Default" path="/exception"/>
    public static FontSet Monospace => LazyMonospace.Value;

    internal DocumentFont Primary { get; }

    /// <summary>Finds the font and glyph for a code point; the glyph is 0 when no font has it.</summary>
    internal (DocumentFont Font, int Glyph) Resolve(int codePoint, bool bold)
    {
        foreach (var candidate in bold ? _bold.Concat(_regular) : _regular)
        {
            if (candidate.Value is { } font && font.Font.GetGlyph(codePoint) is var glyph and not 0)
            {
                return (font, glyph);
            }
        }

        return (Primary, 0);
    }

    private static FontSet FromSystem((string File, int Face)[] files, (string File, int Face)[] boldFiles)
    {
        var regular = Installed(files).Take(1).Concat(Installed(FallbackFiles)).ToList();
        var bold = Installed(boldFiles).Take(1).Concat(Installed(FallbackBoldFiles)).ToList();
        if (!regular.Any(f => f.Value is not null))
        {
            // None of the known families: any installed font that can at least write Latin text.
            regular = SystemFiles.Value.Values.Order(StringComparer.Ordinal)
                .Select(path => TryLoad(path, 0))
                .Where(f => f is not null && f.Font.GetGlyph('A') != 0)
                .Take(1)
                .Select(f => new Lazy<DocumentFont?>(f))
                .ToList();
        }

        return new FontSet(regular, bold);
    }

    private static IEnumerable<Lazy<DocumentFont?>> Installed((string File, int Face)[] files) =>
        files.Where(f => SystemFiles.Value.ContainsKey(f.File))
            .Select(f => new Lazy<DocumentFont?>(() => TryLoad(SystemFiles.Value[f.File], f.Face)));

    private static DocumentFont? TryLoad(string path, int face)
    {
        try
        {
            return DocumentFont.FromFile(path, face);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or NotSupportedException or UnauthorizedAccessException or ArgumentException)
        {
            PrintDiagnostics.Report("Documents", $"Skipped the installed font '{path}'.", ex);
            return null;
        }
    }

    private static Dictionary<string, string> FindSystemFiles()
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        string[] directories = OperatingSystem.IsWindows()
            ? new[] { Environment.GetFolderPath(Environment.SpecialFolder.Fonts) }
            : OperatingSystem.IsMacOS()
                ? new[] { "/System/Library/Fonts", "/Library/Fonts", Path.Combine(home, "Library/Fonts") }
                : new[] { "/usr/share/fonts", "/usr/local/share/fonts", Path.Combine(home, ".local/share/fonts"), Path.Combine(home, ".fonts") };

        var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true };
        var files = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var path in directories.Where(Directory.Exists).SelectMany(d => Directory.EnumerateFiles(d, "*.*", options)))
        {
            if (Path.GetExtension(path).ToLowerInvariant() is ".ttf" or ".otf" or ".ttc" or ".otc")
            {
                files.TryAdd(Path.GetFileName(path), path);
            }
        }

        return files;
    }
}
