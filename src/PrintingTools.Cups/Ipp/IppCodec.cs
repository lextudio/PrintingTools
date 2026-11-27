using System.Buffers.Binary;
using System.Text;

namespace PrintingTools.Cups.Ipp;

/// <summary>Encodes and decodes IPP/1.1 messages (RFC 8010).</summary>
public static class IppCodec
{
    public static byte[] Encode(IppMessage message)
    {
        ArgumentNullException.ThrowIfNull(message);
        using var ms = new MemoryStream();
        ms.WriteByte(message.VersionMajor);
        ms.WriteByte(message.VersionMinor);
        WriteUInt16(ms, message.Code);
        WriteInt32(ms, message.RequestId);

        foreach (var group in message.Groups)
        {
            ms.WriteByte((byte)group.Tag);
            foreach (var attribute in group.Attributes)
            {
                for (var i = 0; i < attribute.Values.Count; i++)
                {
                    var value = attribute.Values[i];
                    ms.WriteByte((byte)value.Tag);
                    // Additional values of a multi-valued attribute carry an empty name.
                    var name = i == 0 ? Encoding.ASCII.GetBytes(attribute.Name) : Array.Empty<byte>();
                    WriteUInt16(ms, name.Length);
                    ms.Write(name);
                    WriteUInt16(ms, value.Raw.Length);
                    ms.Write(value.Raw);
                }
            }
        }

        ms.WriteByte((byte)IppTag.EndOfAttributes);
        if (message.Document is { Length: > 0 } document)
        {
            ms.Write(document);
        }

        return ms.ToArray();
    }

    /// <summary>Decodes a message. Bytes after the end-of-attributes tag are returned in <see cref="IppMessage.Document"/>.</summary>
    /// <exception cref="FormatException">The data is truncated or malformed.</exception>
    public static IppMessage Decode(ReadOnlySpan<byte> data)
    {
        if (data.Length < 9)
        {
            throw new FormatException("IPP message is shorter than its 8-byte header.");
        }

        var message = new IppMessage
        {
            VersionMajor = data[0],
            VersionMinor = data[1],
            Code = BinaryPrimitives.ReadUInt16BigEndian(data[2..]),
            RequestId = BinaryPrimitives.ReadInt32BigEndian(data[4..]),
        };

        var p = 8;
        IppAttributeGroup? group = null;
        IppAttribute? current = null;
        var collectionDepth = 0;

        while (true)
        {
            if (p >= data.Length)
            {
                throw new FormatException("IPP message ended before the end-of-attributes tag.");
            }

            var tag = data[p++];
            if (tag == (byte)IppTag.EndOfAttributes)
            {
                break;
            }

            if (tag <= 0x0F)
            {
                group = new IppAttributeGroup((IppTag)tag);
                message.Groups.Add(group);
                current = null;
                continue;
            }

            var nameLength = ReadUInt16(data, ref p);
            var name = Encoding.ASCII.GetString(Slice(data, ref p, nameLength));
            var valueLength = ReadUInt16(data, ref p);
            var raw = Slice(data, ref p, valueLength).ToArray();

            if (tag == (byte)IppTag.BeginCollection)
            {
                collectionDepth++;
            }
            else if (tag == (byte)IppTag.EndCollection)
            {
                collectionDepth = Math.Max(0, collectionDepth - 1);
                continue;
            }

            // Members of a collection (and its member-name markers) are skipped: the adapter only needs the
            // collection as an opaque value.
            if (collectionDepth > (tag == (byte)IppTag.BeginCollection ? 1 : 0) || tag == (byte)IppTag.MemberAttributeName)
            {
                continue;
            }

            if (group is null)
            {
                throw new FormatException("IPP attribute appeared before any attribute group.");
            }

            var value = new IppValue((IppTag)tag, raw);
            if (nameLength == 0)
            {
                if (current is null)
                {
                    throw new FormatException("IPP additional value appeared without a preceding attribute.");
                }

                current.Values.Add(value);
            }
            else
            {
                current = new IppAttribute(name, (IppTag)tag, value);
                group.Attributes.Add(current);
            }
        }

        if (p < data.Length)
        {
            message.Document = data[p..].ToArray();
        }

        return message;
    }

    private static void WriteUInt16(Stream s, int value)
    {
        Span<byte> b = stackalloc byte[2];
        BinaryPrimitives.WriteUInt16BigEndian(b, checked((ushort)value));
        s.Write(b);
    }

    private static void WriteInt32(Stream s, int value)
    {
        Span<byte> b = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(b, value);
        s.Write(b);
    }

    private static int ReadUInt16(ReadOnlySpan<byte> data, ref int p)
    {
        if (p + 2 > data.Length)
        {
            throw new FormatException("IPP message is truncated inside a length field.");
        }

        var value = BinaryPrimitives.ReadUInt16BigEndian(data[p..]);
        p += 2;
        return value;
    }

    private static ReadOnlySpan<byte> Slice(ReadOnlySpan<byte> data, ref int p, int length)
    {
        if (p + length > data.Length)
        {
            throw new FormatException("IPP message is truncated inside an attribute value.");
        }

        var slice = data.Slice(p, length);
        p += length;
        return slice;
    }
}
