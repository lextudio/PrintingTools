namespace PrintingTools.Documents.Fonts;

/// <summary>The two CFF operations embedding needs: the glyph-to-CID map and removing unused outlines.</summary>
internal static class CffFont
{
    private const int CharsetOperator = 15;
    private const int CharStringsOperator = 17;
    private const int RosOperator = 0x0C00 | 30; // marks a CID-keyed font

    /// <summary>Returns the CID of every glyph of a CID-keyed font, or null when CIDs equal glyph ids.</summary>
    /// <exception cref="InvalidDataException">The font has no outlines.</exception>
    public static int[]? ReadCidMap(byte[] cff, int glyphCount)
    {
        var top = ReadTopDict(cff);
        if (!top.ContainsKey(CharStringsOperator))
        {
            throw new InvalidDataException("The CFF font has no CharStrings index.");
        }

        if (!top.ContainsKey(RosOperator) || !top.TryGetValue(CharsetOperator, out var offset) || offset <= 2)
        {
            return null;
        }

        var cids = new int[glyphCount];
        var format = cff[offset++];
        for (var glyph = 1; glyph < glyphCount;)
        {
            var first = (cff[offset] << 8) | cff[offset + 1];
            offset += 2;
            var left = 0;
            if (format == 1)
            {
                left = cff[offset++];
            }
            else if (format == 2)
            {
                left = (cff[offset] << 8) | cff[offset + 1];
                offset += 2;
            }

            for (var i = 0; i <= left && glyph < glyphCount; i++)
            {
                cids[glyph++] = first + i;
            }
        }

        return cids;
    }

    /// <summary>
    /// Replaces the outlines of every glyph outside <paramref name="keep"/> with an empty one. The shorter CharStrings
    /// index is written over the old one and the rest is zeroed, so no other offset in the font changes; the zeros
    /// disappear when the font is compressed.
    /// </summary>
    public static byte[] Subset(byte[] cff, IReadOnlySet<int> keep)
    {
        const byte endChar = 14;
        var start = ReadTopDict(cff)[CharStringsOperator];
        var count = (cff[start] << 8) | cff[start + 1];
        var result = (byte[])cff.Clone();
        if (count == 0)
        {
            return result;
        }

        var offsetSize = cff[start + 2];
        var offsets = start + 3;
        var data = offsets + (count + 1) * offsetSize - 1; // offsets are relative to the byte before the data
        var oldEnd = data + ReadOffset(cff, offsets + count * offsetSize, offsetSize);

        Array.Clear(result, data + 1, oldEnd - data - 1);
        var position = 1;
        for (var glyph = 0; glyph < count; glyph++)
        {
            var from = ReadOffset(cff, offsets + glyph * offsetSize, offsetSize);
            var length = ReadOffset(cff, offsets + (glyph + 1) * offsetSize, offsetSize) - from;
            WriteOffset(result, offsets + glyph * offsetSize, offsetSize, position);
            if (glyph == 0 || keep.Contains(glyph))
            {
                Array.Copy(cff, data + from, result, data + position, length);
                position += length;
            }
            else if (length > 0)
            {
                result[data + position++] = endChar;
            }
        }

        WriteOffset(result, offsets + count * offsetSize, offsetSize, position);
        return result;
    }

    private static Dictionary<int, int> ReadTopDict(byte[] cff)
    {
        var position = (int)cff[2];            // header size
        position = SkipIndex(cff, position);   // Name INDEX
        var offsetSize = cff[position + 2];    // Top DICT INDEX holds one entry
        var offsets = position + 3;
        var count = (cff[position] << 8) | cff[position + 1];
        var data = offsets + (count + 1) * offsetSize - 1;
        var at = data + ReadOffset(cff, offsets, offsetSize);
        var end = data + ReadOffset(cff, offsets + offsetSize, offsetSize);

        var entries = new Dictionary<int, int>();
        var operand = 0;
        while (at < end)
        {
            int b = cff[at++];
            switch (b)
            {
                case <= 21:
                    entries[b == 12 ? 0x0C00 | cff[at++] : b] = operand;
                    operand = 0;
                    break;
                case 28:
                    operand = (short)((cff[at] << 8) | cff[at + 1]);
                    at += 2;
                    break;
                case 29:
                    operand = ReadOffset(cff, at, 4);
                    at += 4;
                    break;
                case 30: // real number: nibbles up to 0xF; never one of the offsets read here
                    while ((cff[at] & 0xF) != 0xF && cff[at] >> 4 != 0xF)
                    {
                        at++;
                    }

                    at++;
                    break;
                case >= 32 and <= 246:
                    operand = b - 139;
                    break;
                case >= 247 and <= 250:
                    operand = (b - 247) * 256 + cff[at++] + 108;
                    break;
                case >= 251 and <= 254:
                    operand = -(b - 251) * 256 - cff[at++] - 108;
                    break;
            }
        }

        return entries;
    }

    private static int SkipIndex(byte[] cff, int position)
    {
        var count = (cff[position] << 8) | cff[position + 1];
        if (count == 0)
        {
            return position + 2;
        }

        var offsetSize = cff[position + 2];
        var offsets = position + 3;
        return offsets + (count + 1) * offsetSize - 1 + ReadOffset(cff, offsets + count * offsetSize, offsetSize);
    }

    private static int ReadOffset(byte[] data, int position, int size)
    {
        var value = 0;
        for (var i = 0; i < size; i++)
        {
            value = (value << 8) | data[position + i];
        }

        return value;
    }

    private static void WriteOffset(byte[] data, int position, int size, int value)
    {
        for (var i = size - 1; i >= 0; i--)
        {
            data[position + i] = (byte)value;
            value >>= 8;
        }
    }
}
