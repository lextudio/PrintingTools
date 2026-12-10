using System.Text;
using PrintingTools.Core;
using PrintingTools.Core.Geometry;

namespace PrintingTools.Documents;

/// <summary>A line of text that is ready to be placed.</summary>
internal sealed class TextLine
{
    private readonly List<(DocumentFont Font, GlyphRef Glyph, double Advance)> _glyphs;
    private readonly TextStyle _style;

    internal TextLine(List<(DocumentFont Font, GlyphRef Glyph, double Advance)> glyphs, TextStyle style, DocumentFont primary)
    {
        _glyphs = glyphs;
        _style = style;
        var em = EmSize;
        foreach (var font in glyphs.Select(g => g.Font).Append(primary).Distinct())
        {
            Ascent = Math.Max(Ascent, em * font.Font.Ascent / font.Font.UnitsPerEm);
            Descent = Math.Max(Descent, em * font.Font.Descent / font.Font.UnitsPerEm);
        }

        // Spaces at the end of a line do not count for alignment.
        var end = glyphs.FindLastIndex(g => !Rune.IsWhiteSpace(g.Glyph.Rune)) + 1;
        Width = glyphs.Take(end).Sum(g => g.Advance);
    }

    public double Width { get; }

    public double Ascent { get; }

    public double Descent { get; }

    public double Height => (Ascent + Descent) * _style.LineSpacing;

    private double EmSize => _style.Size * 96 / 72;

    public void Draw(List<DrawCommand> commands, double left, double top, double availableWidth)
    {
        var x = left + _style.Alignment switch
        {
            HorizontalAlignment.Center => (availableWidth - Width) / 2,
            HorizontalAlignment.Right => availableWidth - Width,
            _ => 0,
        };
        var baseline = top + (Height - Ascent - Descent) / 2 + Ascent;
        for (var start = 0; start < _glyphs.Count;)
        {
            var font = _glyphs[start].Font;
            var run = _glyphs.Skip(start).TakeWhile(g => g.Font == font).ToList();
            if (run.Any(g => !Rune.IsWhiteSpace(g.Glyph.Rune)))
            {
                commands.Add(new TextCommand(new Point(x, baseline), font.Font, EmSize, _style.Color, run.Select(g => g.Glyph).ToList()));
            }

            x += run.Sum(g => g.Advance);
            start += run.Count;
        }
    }
}

/// <summary>Breaks text into lines. Characters map to glyphs one to one; there is no shaping or right-to-left layout.</summary>
internal static class TextLayout
{
    private const int TabSize = 4;

    // Punctuation that must not start a line, and opening marks that must not end one.
    private const string NeverFirst = "!),.:;?]}¢°’”‰℃、。〉》」』】〕〗〞︰︱︳﹐﹑﹒﹔﹕﹖﹗！％），．：；？］｝～ーぁぃぅぇぉっゃゅょァィゥェォッャュョ";
    private const string NeverLast = "([{£¥‘“〈《「『【〔〖〝（［｛￡￥";

    public static List<TextLine> Break(string text, TextStyle style, FontSet fonts, double width)
    {
        fonts = style.Fonts ?? fonts;
        var em = style.Size * 96 / 72;
        var lines = new List<TextLine>();
        foreach (var paragraph in text.ReplaceLineEndings("\n").Split('\n'))
        {
            var glyphs = new List<(DocumentFont Font, GlyphRef Glyph, double Advance)>();
            foreach (var rune in Expand(paragraph))
            {
                var (font, glyph) = fonts.Resolve(rune.Value, style.Bold);
                if (glyph == 0)
                {
                    if (Rune.GetUnicodeCategory(rune) is System.Globalization.UnicodeCategory.Format or System.Globalization.UnicodeCategory.NonSpacingMark)
                    {
                        continue; // joiners and variation selectors are invisible on their own
                    }

                    PrintDiagnostics.Report("Documents", $"No font has the character U+{rune.Value:X4}; it prints as a missing-glyph box.");
                }

                glyphs.Add((font, new GlyphRef(glyph, rune), em * font.Font.GetAdvance(glyph) / font.Font.UnitsPerEm));
            }

            var start = 0;
            do
            {
                var end = FindBreak(glyphs, start, width);
                lines.Add(new TextLine(glyphs.GetRange(start, end - start), style, fonts.Primary));
                start = end;
                // A wrapped line starts with a word; indentation is kept only where the paragraph begins.
                while (start < glyphs.Count && glyphs[start].Glyph.Rune.Value == ' ')
                {
                    start++;
                }
            }
            while (start < glyphs.Count);
        }

        return lines;
    }

    private static IEnumerable<Rune> Expand(string paragraph)
    {
        var column = 0;
        foreach (var rune in paragraph.EnumerateRunes())
        {
            if (rune.Value == '\t')
            {
                do
                {
                    yield return new Rune(' ');
                }
                while (++column % TabSize != 0);
            }
            else if (!Rune.IsControl(rune))
            {
                column++;
                yield return rune;
            }
        }
    }

    private static int FindBreak(List<(DocumentFont Font, GlyphRef Glyph, double Advance)> glyphs, int start, double width)
    {
        var used = 0d;
        var lastBreak = -1;
        for (var i = start; i < glyphs.Count; i++)
        {
            var rune = glyphs[i].Glyph.Rune;
            if (i > start && CanBreakBetween(glyphs[i - 1].Glyph.Rune, rune))
            {
                lastBreak = i;
            }

            used += glyphs[i].Advance;
            // Spaces may hang over the edge.
            if (used > width + 0.01 && rune.Value != ' ')
            {
                return lastBreak > start ? lastBreak : Math.Max(i, start + 1);
            }
        }

        return glyphs.Count;
    }

    private static bool CanBreakBetween(Rune before, Rune after)
    {
        if (after.Value == ' ')
        {
            return false;
        }

        if (before.Value == ' ')
        {
            return true;
        }

        return (IsIdeographic(before) || IsIdeographic(after))
               && !(after.IsBmp && NeverFirst.Contains((char)after.Value))
               && !(before.IsBmp && NeverLast.Contains((char)before.Value));
    }

    private static bool IsIdeographic(Rune rune) => rune.Value is
        >= 0x2E80 and <= 0x9FFF or >= 0xAC00 and <= 0xD7AF or >= 0xF900 and <= 0xFAFF or >= 0xFF00 and <= 0xFFEF or >= 0x20000 and <= 0x3FFFF;
}
