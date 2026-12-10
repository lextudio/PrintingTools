using System.Buffers.Binary;
using System.Text;

namespace PrintingTools.Documents.Fonts;

/// <summary>
/// Reads the parts of a TrueType/OpenType font (or one face of a collection) that layout and embedding need, and writes
/// subsets that keep the original glyph ids. It does no shaping: one code point maps to one glyph.
/// </summary>
internal sealed class OpenTypeFont
{
    private const uint CollectionTag = 0x74746366; // ttcf
    private const uint CffFlavor = 0x4F54544F;     // OTTO

    private static readonly string[] PdfTables = { "head", "hhea", "maxp", "hmtx", "cvt ", "fpgm", "prep" };
    private static readonly string[] FullTables = { "OS/2", "cmap", "name", "post" };

    private readonly Dictionary<string, byte[]> _tables;
    private readonly string _source;
    private readonly Dictionary<int, int> _glyphs = new();
    private readonly int _hMetricCount;
    private readonly int[]? _cidByGlyph;

    private OpenTypeFont(Dictionary<string, byte[]> tables, string source)
    {
        _tables = tables;
        _source = source;
        IsCff = tables.ContainsKey("CFF ");
        if (!IsCff && !(tables.ContainsKey("glyf") && tables.ContainsKey("loca")))
        {
            throw new NotSupportedException($"The font '{source}' has neither TrueType nor CFF outlines, so it cannot be embedded.");
        }

        var head = Table("head", source);
        UnitsPerEm = U16(head, 18);
        if (UnitsPerEm == 0)
        {
            throw new InvalidDataException($"The font '{source}' declares zero units per em.");
        }

        Bounds = (S16(head, 36), S16(head, 38), S16(head, 40), S16(head, 42));
        var hhea = Table("hhea", source);
        Ascent = S16(hhea, 4);
        Descent = -S16(hhea, 6);
        _hMetricCount = U16(hhea, 34);
        GlyphCount = U16(Table("maxp", source), 4);
        if (_hMetricCount == 0 || Table("hmtx", source).Length < _hMetricCount * 4)
        {
            throw new InvalidDataException($"The font '{source}' has no usable horizontal metrics.");
        }

        ReadCharacterMap(Table("cmap", source));
        Name = ReadPostScriptName() ?? "Font";
        EmbeddingRestricted = tables.TryGetValue("OS/2", out var os2) && os2.Length >= 10 && (U16(os2, 8) & 0xF) == 2;
        _cidByGlyph = IsCff ? CffFont.ReadCidMap(_tables["CFF "], GlyphCount) : null;
    }

    public string Name { get; }

    public bool IsCff { get; }

    public int UnitsPerEm { get; }

    public int GlyphCount { get; }

    public int Ascent { get; }

    /// <summary>Distance below the baseline, positive.</summary>
    public int Descent { get; }

    public (int XMin, int YMin, int XMax, int YMax) Bounds { get; }

    /// <summary>The font's licence bits forbid embedding (OS/2 fsType 2).</summary>
    public bool EmbeddingRestricted { get; }

    public static OpenTypeFont Load(Stream stream, int faceIndex, string source) =>
        Parse(() => LoadCore(stream, faceIndex, source), source);

    /// <summary>Offsets in a damaged font lead outside its data; reports that as a damaged font.</summary>
    private static T Parse<T>(Func<T> parse, string source)
    {
        try
        {
            return parse();
        }
        catch (Exception ex) when (ex is EndOfStreamException or ArgumentException { ParamName: not "faceIndex" } or IndexOutOfRangeException or OverflowException)
        {
            throw new InvalidDataException($"The font '{source}' is damaged.", ex);
        }
    }

    private static OpenTypeFont LoadCore(Stream stream, int faceIndex, string source)
    {
        long directory = 0;
        var header = Read(stream, 0, 12);
        if (U32(header, 0) == CollectionTag)
        {
            var count = (int)U32(header, 8);
            if (faceIndex < 0 || faceIndex >= count)
            {
                throw new ArgumentOutOfRangeException(nameof(faceIndex), faceIndex, $"The collection '{source}' has {count} faces.");
            }

            directory = U32(Read(stream, 12 + faceIndex * 4, 4), 0);
            header = Read(stream, directory, 12);
        }
        else if (faceIndex != 0)
        {
            throw new ArgumentOutOfRangeException(nameof(faceIndex), faceIndex, $"'{source}' is a single font, not a collection.");
        }

        if (U32(header, 0) is not (0x00010000 or 0x74727565 or CffFlavor))
        {
            throw new NotSupportedException($"'{source}' is not a TrueType or OpenType font.");
        }

        var tableCount = U16(header, 4);
        var entries = Read(stream, directory + 12, tableCount * 16);
        var tables = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        for (var i = 0; i < tableCount; i++)
        {
            var tag = Encoding.ASCII.GetString(entries, i * 16, 4);
            // Collections can be tens of megabytes; keep only what layout and embedding read.
            if (tag is "glyf" or "loca" or "CFF " || PdfTables.Contains(tag) || FullTables.Contains(tag))
            {
                tables[tag] = Read(stream, U32(entries, i * 16 + 8), checked((int)U32(entries, i * 16 + 12)));
            }
        }

        return new OpenTypeFont(tables, source);
    }

    /// <summary>Gets the glyph for a code point, or 0 (.notdef) when the font does not cover it.</summary>
    public int GetGlyph(int codePoint) => _glyphs.GetValueOrDefault(codePoint);

    /// <summary>Gets the advance width of a glyph in font units.</summary>
    public int GetAdvance(int glyph) => U16(_tables["hmtx"], Math.Min(glyph, _hMetricCount - 1) * 4);

    /// <summary>Gets the character id a PDF content stream uses for a glyph: CID-keyed CFF fonts number glyphs differently.</summary>
    public int GetCid(int glyph) => _cidByGlyph is null ? glyph : _cidByGlyph[glyph];

    /// <summary>The bare CFF font program with the outlines of unused glyphs removed.</summary>
    public byte[] CreateCffSubset(IReadOnlySet<int> glyphs) =>
        Parse(() => CffFont.Subset(_tables["CFF "], glyphs), _source);

    /// <summary>
    /// A font file in which only <paramref name="glyphs"/> (and what they are composed of) keep outlines. Glyph ids do not
    /// change. <paramref name="full"/> keeps the naming and character-map tables that XPS consumers require.
    /// </summary>
    public byte[] CreateSubset(IReadOnlySet<int> glyphs, bool full) => Parse(() => CreateSubsetCore(glyphs, full), _source);

    private byte[] CreateSubsetCore(IReadOnlySet<int> glyphs, bool full)
    {
        var output = new SortedDictionary<string, byte[]>(StringComparer.Ordinal);
        foreach (var tag in full ? PdfTables.Concat(FullTables) : PdfTables)
        {
            if (_tables.TryGetValue(tag, out var table))
            {
                output[tag] = table;
            }
        }

        var head = (byte[])_tables["head"].Clone();
        BinaryPrimitives.WriteUInt32BigEndian(head.AsSpan(8), 0); // checkSumAdjustment, filled in last
        if (IsCff)
        {
            output["CFF "] = CreateCffSubset(glyphs);
        }
        else
        {
            (output["glyf"], output["loca"]) = SubsetOutlines(glyphs);
            BinaryPrimitives.WriteInt16BigEndian(head.AsSpan(50), 1); // long loca offsets
        }

        output["head"] = head;
        return WriteFont(output, IsCff ? CffFlavor : 0x00010000);
    }

    private (byte[] Glyf, byte[] Loca) SubsetOutlines(IReadOnlySet<int> glyphs)
    {
        var needed = new HashSet<int> { 0 };
        var pending = new Stack<int>(glyphs);
        while (pending.TryPop(out var glyph))
        {
            if (glyph < GlyphCount && needed.Add(glyph))
            {
                foreach (var component in Components(glyph))
                {
                    pending.Push(component);
                }
            }
        }

        foreach (var component in Components(0))
        {
            needed.Add(component);
        }

        using var glyf = new MemoryStream();
        var loca = new byte[(GlyphCount + 1) * 4];
        for (var glyph = 0; glyph < GlyphCount; glyph++)
        {
            BinaryPrimitives.WriteUInt32BigEndian(loca.AsSpan(glyph * 4), (uint)glyf.Position);
            if (needed.Contains(glyph))
            {
                glyf.Write(Outline(glyph));
                while (glyf.Position % 4 != 0)
                {
                    glyf.WriteByte(0);
                }
            }
        }

        BinaryPrimitives.WriteUInt32BigEndian(loca.AsSpan(GlyphCount * 4), (uint)glyf.Position);
        return (glyf.ToArray(), loca);
    }

    private ReadOnlySpan<byte> Outline(int glyph)
    {
        var loca = _tables["loca"];
        var isLong = S16(_tables["head"], 50) != 0;
        var start = isLong ? (int)U32(loca, glyph * 4) : U16(loca, glyph * 2) * 2;
        var end = isLong ? (int)U32(loca, glyph * 4 + 4) : U16(loca, glyph * 2 + 2) * 2;
        return end > start ? _tables["glyf"].AsSpan(start, end - start) : default;
    }

    private List<int> Components(int glyph)
    {
        var result = new List<int>();
        var outline = Outline(glyph);
        if (outline.Length < 10 || BinaryPrimitives.ReadInt16BigEndian(outline) >= 0)
        {
            return result; // empty or a simple outline
        }

        var position = 10;
        int flags;
        do
        {
            flags = BinaryPrimitives.ReadUInt16BigEndian(outline[position..]);
            result.Add(BinaryPrimitives.ReadUInt16BigEndian(outline[(position + 2)..]));
            position += 4 + ((flags & 0x0001) != 0 ? 4 : 2); // word or byte arguments
            position += (flags & 0x0008) != 0 ? 2 : (flags & 0x0040) != 0 ? 4 : (flags & 0x0080) != 0 ? 8 : 0; // scale, x/y scale, 2x2
        }
        while ((flags & 0x0020) != 0); // more components

        return result;
    }

    private static byte[] WriteFont(SortedDictionary<string, byte[]> tables, uint flavor)
    {
        var count = tables.Count;
        var log = (int)Math.Log2(count);
        var searchRange = (1 << log) * 16;
        var headerLength = 12 + count * 16;
        var length = headerLength + tables.Values.Sum(t => (t.Length + 3) & ~3);
        var font = new byte[length];
        BinaryPrimitives.WriteUInt32BigEndian(font, flavor);
        BinaryPrimitives.WriteUInt16BigEndian(font.AsSpan(4), (ushort)count);
        BinaryPrimitives.WriteUInt16BigEndian(font.AsSpan(6), (ushort)searchRange);
        BinaryPrimitives.WriteUInt16BigEndian(font.AsSpan(8), (ushort)log);
        BinaryPrimitives.WriteUInt16BigEndian(font.AsSpan(10), (ushort)(count * 16 - searchRange));

        var entry = 12;
        var offset = headerLength;
        var headOffset = 0;
        foreach (var (tag, table) in tables)
        {
            table.CopyTo(font, offset);
            var padded = (table.Length + 3) & ~3;
            Encoding.ASCII.GetBytes(tag, font.AsSpan(entry));
            BinaryPrimitives.WriteUInt32BigEndian(font.AsSpan(entry + 4), Checksum(font.AsSpan(offset, padded)));
            BinaryPrimitives.WriteUInt32BigEndian(font.AsSpan(entry + 8), (uint)offset);
            BinaryPrimitives.WriteUInt32BigEndian(font.AsSpan(entry + 12), (uint)table.Length);
            if (tag == "head")
            {
                headOffset = offset;
            }

            entry += 16;
            offset += padded;
        }

        BinaryPrimitives.WriteUInt32BigEndian(font.AsSpan(headOffset + 8), unchecked(0xB1B0AFBA - Checksum(font)));
        return font;
    }

    private static uint Checksum(ReadOnlySpan<byte> data)
    {
        var sum = 0u;
        for (var i = 0; i < data.Length; i += 4)
        {
            sum = unchecked(sum + BinaryPrimitives.ReadUInt32BigEndian(data[i..]));
        }

        return sum;
    }

    private void ReadCharacterMap(byte[] cmap)
    {
        var best = -1;
        var bestScore = 0;
        for (var i = 0; i < U16(cmap, 2); i++)
        {
            var platform = U16(cmap, 4 + i * 8);
            var encoding = U16(cmap, 6 + i * 8);
            var offset = (int)U32(cmap, 8 + i * 8);
            var isUnicode = platform == 0 || platform == 3 && encoding is 1 or 10;
            var score = !isUnicode ? 0 : U16(cmap, offset) switch { 12 => 2, 4 => 1, _ => 0 };
            if (score > bestScore)
            {
                (best, bestScore) = (offset, score);
            }
        }

        if (bestScore == 2)
        {
            var groups = (int)U32(cmap, best + 12);
            for (var i = 0; i < groups; i++)
            {
                var group = best + 16 + i * 12;
                var start = U32(cmap, group);
                var glyph = U32(cmap, group + 8);
                if (start > 0x10FFFF || glyph >= GlyphCount)
                {
                    continue;
                }

                // A damaged group can claim every code point; none past the last glyph can be mapped.
                var end = Math.Min(Math.Min(U32(cmap, group + 4), 0x10FFFF), start + (uint)GlyphCount - 1 - glyph);
                for (var c = start; c <= end; c++)
                {
                    Map((int)c, (int)(glyph + c - start));
                }
            }
        }
        else if (bestScore == 1)
        {
            var segments = U16(cmap, best + 6) / 2;
            var ends = best + 14;
            var starts = ends + segments * 2 + 2;
            var deltas = starts + segments * 2;
            var ranges = deltas + segments * 2;
            for (var i = 0; i < segments; i++)
            {
                var start = U16(cmap, starts + i * 2);
                var end = U16(cmap, ends + i * 2);
                var delta = U16(cmap, deltas + i * 2);
                var range = U16(cmap, ranges + i * 2);
                for (int c = start; c <= end && c != 0xFFFF; c++)
                {
                    if (range == 0)
                    {
                        Map(c, (c + delta) & 0xFFFF);
                        continue;
                    }

                    var address = ranges + i * 2 + range + (c - start) * 2;
                    if (address + 2 <= cmap.Length && U16(cmap, address) is var glyph and not 0)
                    {
                        Map(c, (glyph + delta) & 0xFFFF);
                    }
                }
            }
        }
    }

    private void Map(int codePoint, int glyph)
    {
        if (glyph > 0 && glyph < GlyphCount)
        {
            _glyphs[codePoint] = glyph;
        }
    }

    private string? ReadPostScriptName()
    {
        if (!_tables.TryGetValue("name", out var name) || name.Length < 6)
        {
            return null;
        }

        var storage = U16(name, 4);
        for (var i = 0; i < U16(name, 2); i++)
        {
            var record = 6 + i * 12;
            if (U16(name, record + 6) != 6)
            {
                continue; // not the PostScript name
            }

            var bytes = name.AsSpan(storage + U16(name, record + 10), U16(name, record + 8));
            var text = U16(name, record) == 1 ? Encoding.Latin1.GetString(bytes) : Encoding.BigEndianUnicode.GetString(bytes);
            var safe = new string(text.Where(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_').ToArray());
            if (safe.Length > 0)
            {
                return safe;
            }
        }

        return null;
    }

    private byte[] Table(string tag, string source) =>
        _tables.TryGetValue(tag, out var table) ? table : throw new InvalidDataException($"The font '{source}' has no '{tag}' table.");

    private static byte[] Read(Stream stream, long offset, int length)
    {
        if (length < 0 || offset + length > stream.Length)
        {
            throw new EndOfStreamException();
        }

        stream.Position = offset;
        var bytes = new byte[length];
        stream.ReadExactly(bytes);
        return bytes;
    }

    private static ushort U16(byte[] data, int offset) => BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(offset));

    private static short S16(byte[] data, int offset) => BinaryPrimitives.ReadInt16BigEndian(data.AsSpan(offset));

    private static uint U32(byte[] data, int offset) => BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(offset));
}
