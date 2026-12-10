using PrintingTools.Documents.Fonts;
using Xunit;

namespace PrintingTools.Documents.Tests;

public class FontTests
{
    private static OpenTypeFont Reload(byte[] font) => OpenTypeFont.Load(new MemoryStream(font), 0, "subset");

    /// <summary>Glyph data length per glyph id, read from a font file the tests just wrote.</summary>
    private static int[] OutlineLengths(byte[] font, int glyphCount)
    {
        int U32(int at) => System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(font.AsSpan(at));
        var tables = (font[4] << 8) | font[5];
        var loca = Enumerable.Range(0, tables).Select(i => 12 + i * 16).Single(e => font.AsSpan(e, 4).SequenceEqual("loca"u8));
        var offset = U32(loca + 8);
        return Enumerable.Range(0, glyphCount).Select(i => U32(offset + i * 4 + 4) - U32(offset + i * 4)).ToArray();
    }

    [Fact]
    public void ReadsMetricsNameAndCharacterMapIncludingAstralCharacters()
    {
        var font = TestFont.Create("A中😀", "Some Font").Font;
        Assert.Equal("SomeFont", font.Name);
        Assert.Equal((1000, 800, 200, 4), (font.UnitsPerEm, font.Ascent, font.Descent, font.GlyphCount));
        Assert.Equal(new[] { 1, 2, 3, 0 }, new[] { font.GetGlyph('A'), font.GetGlyph('中'), font.GetGlyph(0x1F600), font.GetGlyph('B') });
        Assert.Equal(500, font.GetAdvance(3));
    }

    [Fact]
    public void SubsetKeepsGlyphIdsUsedOutlinesAndComponentsOnly()
    {
        var font = TestFont.Create("ABCé").Font;
        var subset = font.CreateSubset(new HashSet<int> { 2, 4 }, full: true);

        var lengths = OutlineLengths(subset, 5);
        Assert.True(lengths[0] > 0); // .notdef
        Assert.True(lengths[1] > 0); // "A", which é is made of
        Assert.True(lengths[2] > 0);
        Assert.Equal(0, lengths[3]);
        Assert.True(lengths[4] > 0);
        Assert.Equal(4, Reload(subset).GetGlyph('é'));
    }

    [Fact]
    public void SubsetHasAValidFileChecksum()
    {
        var subset = TestFont.Create("ABC").Font.CreateSubset(new HashSet<int> { 1 }, full: false);
        var sum = 0u;
        for (var i = 0; i < subset.Length; i += 4)
        {
            sum = unchecked(sum + System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(subset.AsSpan(i)));
        }

        Assert.Equal(0xB1B0AFBA, sum);
    }

    [Fact]
    public void RefusesFontsThatForbidEmbeddingAndFilesThatAreNotFonts()
    {
        Assert.Throws<NotSupportedException>(() => TestFont.Create("A", fsType: 2));
        Assert.NotNull(TestFont.Create("A", fsType: 8)); // editable embedding is allowed
        Assert.Throws<NotSupportedException>(() => DocumentFont.FromBytes(new byte[100]));
        Assert.Throws<InvalidDataException>(() => DocumentFont.FromBytes(new byte[5]));
        Assert.Throws<InvalidDataException>(() => DocumentFont.FromBytes(TestFont.Build("ABC")[..300]));
    }

    [Fact]
    public void DamagedFontsFailOnlyWithTheDocumentedExceptions()
    {
        foreach (var damaged in Damage.Variants(TestFont.Build("ABé")))
        {
            Damage.AssertDocumented(() =>
            {
                var font = DocumentFont.FromBytes(damaged).Font;
                font.GetAdvance(font.GetGlyph('A'));
                font.CreateSubset(new HashSet<int> { 1, 2, 3 }, full: true);
            });
        }
    }

    [Fact]
    public void ReportsATableLengthBeyondTheFileAsDamage()
    {
        var font = TestFont.Build("A");
        font.AsSpan(12 + 12, 4).Fill(0xFF); // the first table's length
        Assert.Throws<InvalidDataException>(() => DocumentFont.FromBytes(font));
    }

    [Fact]
    public void AFaceTheFileDoesNotHaveIsAnArgumentError() =>
        Assert.Throws<ArgumentOutOfRangeException>(() => DocumentFont.FromBytes(TestFont.Build("A"), faceIndex: 1));

    [Fact]
    public void CffWithoutOutlinesIsDamaged()
    {
        // As below, but the Top DICT has an operator other than CharStrings.
        byte[] cff = { 1, 0, 4, 1, 0, 1, 1, 1, 2, (byte)'F', 0, 1, 1, 1, 3, 139 + 21, 16, 0, 0, 0, 0 };
        Assert.Throws<InvalidDataException>(() => CffFont.ReadCidMap(cff, 3));
        Assert.Throws<InvalidDataException>(() => DocumentFont.FromBytes(TestFont.Build("AB", cff: cff)));
    }

    [Fact]
    public void DamagedCffFontsFailOnlyWithTheDocumentedExceptions()
    {
        byte[] cff = { 1, 0, 4, 1, 0, 1, 1, 1, 2, (byte)'F', 0, 1, 1, 1, 3, 139 + 21, 17, 0, 0, 0, 0, 0, 3, 1, 1, 4, 7, 10, 101, 102, 14, 111, 112, 14, 121, 122, 14 };
        Assert.True(DocumentFont.FromBytes(TestFont.Build("AB", cff: cff)).Font.IsCff);
        foreach (var damaged in Damage.Variants(cff))
        {
            Damage.AssertDocumented(() =>
            {
                var font = DocumentFont.FromBytes(TestFont.Build("AB", cff: damaged)).Font;
                font.GetCid(font.GetGlyph('B'));
                font.CreateCffSubset(new HashSet<int> { 2 });
                font.CreateSubset(new HashSet<int> { 2 }, full: true);
            });
        }
    }

    [Fact]
    public void CharactersUseTheFirstFontThatHasThem()
    {
        DocumentFont latin = TestFont.Create("AB"), bold = TestFont.Create("A"), cjk = TestFont.Create("A中");
        var set = new FontSet(latin, bold, new[] { cjk });
        Assert.Same(latin, set.Resolve('A', bold: false).Font);
        Assert.Same(bold, set.Resolve('A', bold: true).Font);
        Assert.Same(latin, set.Resolve('B', bold: true).Font);
        Assert.Same(cjk, set.Resolve('中', bold: true).Font);
        Assert.Equal(0, set.Resolve('?', bold: false).Glyph);
    }

    [Fact]
    public void CffSubsetBlanksUnusedGlyphsWithoutMovingAnything()
    {
        // header, Name INDEX "F", Top DICT INDEX (CharStrings at 21), String and Global Subr INDEX (empty), CharStrings INDEX
        byte[] cff =
        {
            1, 0, 4, 1,
            0, 1, 1, 1, 2, (byte)'F',
            0, 1, 1, 1, 3, 139 + 21, 17,
            0, 0, 0, 0,
            0, 3, 1, 1, 4, 7, 10, 101, 102, 14, 111, 112, 14, 121, 122, 14,
            200, 201,
        };
        var subset = CffFont.Subset(cff, new HashSet<int> { 2 });

        Assert.Equal(cff.Length, subset.Length);
        Assert.Equal(cff[..24], subset[..24]);
        Assert.Equal(new byte[] { 1, 4, 5, 8, 101, 102, 14, 14, 121, 122, 14, 0, 0 }, subset[24..37]);
        Assert.Equal(new byte[] { 200, 201 }, subset[37..]);
        Assert.Null(CffFont.ReadCidMap(cff, 3));
    }
}
