using System.Buffers.Binary;
using System.Text;

namespace PrintingTools.Documents.Tests;

/// <summary>
/// Builds small TrueType fonts so the tests do not depend on installed fonts. Every glyph is 500 of 1000 units wide. Glyph 1
/// is the first character's; "é", when present, is composed of the first character's glyph.
/// </summary>
internal static class TestFont
{
    public static DocumentFont Create(string characters, string name = "Test", ushort fsType = 0) => DocumentFont.FromBytes(Build(characters, name, fsType));

    public static byte[] Build(string characters, string name = "Test", ushort fsType = 0, byte[]? cff = null)
    {
        var runes = characters.EnumerateRunes().ToList();
        var count = runes.Count + 1;

        var head = new byte[54];
        Put(head, 0, 0x00010000u);
        Put(head, 12, 0x5F0F3CF5u);
        Put(head, 18, (ushort)1000);
        Put(head, 40, (ushort)500);
        Put(head, 42, (ushort)700);
        Put(head, 50, (ushort)1);

        var hhea = new byte[36];
        Put(hhea, 0, 0x00010000u);
        Put(hhea, 4, (ushort)800);
        Put(hhea, 6, unchecked((ushort)-200));
        Put(hhea, 34, (ushort)1); // one metric applies to all glyphs

        var maxp = new byte[32];
        Put(maxp, 0, 0x00010000u);
        Put(maxp, 4, (ushort)count);

        var os2 = new byte[78];
        Put(os2, 8, fsType);

        using var glyf = new MemoryStream();
        var loca = new byte[(count + 1) * 4];
        for (var i = 0; i < count; i++)
        {
            Put(loca, i * 4, (uint)glyf.Position);
            glyf.Write(i > 0 && runes[i - 1].Value == 'é' ? Composite(1) : i > 0 && runes[i - 1].Value == ' ' ? Array.Empty<byte>() : Box(700 - i));
            glyf.SetLength((glyf.Length + 3) & ~3);
            glyf.Position = glyf.Length;
        }

        Put(loca, count * 4, (uint)glyf.Position);

        var ordered = runes.Select((r, i) => (Code: (uint)r.Value, Glyph: (uint)i + 1)).OrderBy(r => r.Code).ToList();
        var cmap = new byte[12 + 16 + ordered.Count * 12];
        Put(cmap, 2, (ushort)1);
        Put(cmap, 4, (ushort)3);
        Put(cmap, 6, (ushort)10);
        Put(cmap, 8, 12u);
        Put(cmap, 12, (ushort)12);
        Put(cmap, 16, (uint)(16 + ordered.Count * 12));
        Put(cmap, 24, (uint)ordered.Count);
        for (var i = 0; i < ordered.Count; i++)
        {
            Put(cmap, 28 + i * 12, ordered[i].Code);
            Put(cmap, 32 + i * 12, ordered[i].Code);
            Put(cmap, 36 + i * 12, ordered[i].Glyph);
        }

        var text = Encoding.BigEndianUnicode.GetBytes(name);
        var names = new byte[18 + text.Length];
        Put(names, 2, (ushort)1);
        Put(names, 4, (ushort)18);
        Put(names, 6, (ushort)3);
        Put(names, 8, (ushort)1);
        Put(names, 10, (ushort)0x409);
        Put(names, 12, (ushort)6);
        Put(names, 14, (ushort)text.Length);
        text.CopyTo(names, 18);

        var tables = new SortedDictionary<string, byte[]>(StringComparer.Ordinal)
        {
            ["OS/2"] = os2, ["cmap"] = cmap, ["glyf"] = glyf.ToArray(), ["head"] = head, ["hhea"] = hhea,
            ["hmtx"] = new byte[] { 0x01, 0xF4, 0, 0 }, ["loca"] = loca, ["maxp"] = maxp, ["name"] = names, ["post"] = new byte[32],
        };
        if (cff is not null)
        {
            tables.Remove("glyf");
            tables.Remove("loca");
            tables["CFF "] = cff;
        }

        using var font = new MemoryStream();
        var header = new byte[12 + tables.Count * 16];
        Put(header, 0, cff is null ? 0x00010000u : 0x4F54544Fu);
        Put(header, 4, (ushort)tables.Count);
        font.Write(header);
        var entry = 12;
        foreach (var (tag, table) in tables)
        {
            Encoding.ASCII.GetBytes(tag).CopyTo(header, entry);
            Put(header, entry + 8, (uint)font.Position);
            Put(header, entry + 12, (uint)table.Length);
            font.Write(table);
            font.Write(new byte[(4 - table.Length % 4) % 4]);
            entry += 16;
        }

        font.Position = 0;
        font.Write(header);
        return font.ToArray();
    }

    private static byte[] Box(int top)
    {
        var glyph = new byte[10 + 2 + 2 + 4 + 16];
        Put(glyph, 0, (ushort)1);                 // one contour
        Put(glyph, 6, (ushort)400);
        Put(glyph, 8, (ushort)top);
        Put(glyph, 10, (ushort)3);                // last point
        "\x01\x01\x01\x01"u8.CopyTo(glyph.AsSpan(14)); // on-curve points with 16-bit deltas
        short[] deltas = { 0, 400, 0, -400, 0, 0, (short)top, 0 };
        for (var i = 0; i < deltas.Length; i++)
        {
            Put(glyph, 18 + i * 2, unchecked((ushort)deltas[i]));
        }

        return glyph;
    }

    private static byte[] Composite(ushort component)
    {
        var glyph = new byte[16];
        Put(glyph, 0, unchecked((ushort)-1));
        Put(glyph, 10, (ushort)0x0002); // arguments are byte offsets, no further components
        Put(glyph, 12, component);
        return glyph;
    }

    private static void Put(byte[] data, int offset, ushort value) => BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(offset), value);

    private static void Put(byte[] data, int offset, uint value) => BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(offset), value);
}
