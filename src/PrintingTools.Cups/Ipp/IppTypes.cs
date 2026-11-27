using System.Buffers.Binary;
using System.Text;

namespace PrintingTools.Cups.Ipp;

/// <summary>IPP delimiter and value tags (RFC 8010 section 3.5).</summary>
public enum IppTag : byte
{
    OperationAttributes = 0x01,
    JobAttributes = 0x02,
    EndOfAttributes = 0x03,
    PrinterAttributes = 0x04,
    UnsupportedAttributes = 0x05,
    Unsupported = 0x10,
    Unknown = 0x12,
    NoValue = 0x13,
    Integer = 0x21,
    Boolean = 0x22,
    Enum = 0x23,
    OctetString = 0x30,
    DateTime = 0x31,
    Resolution = 0x32,
    RangeOfInteger = 0x33,
    BeginCollection = 0x34,
    TextWithLanguage = 0x35,
    NameWithLanguage = 0x36,
    EndCollection = 0x37,
    TextWithoutLanguage = 0x41,
    NameWithoutLanguage = 0x42,
    Keyword = 0x44,
    Uri = 0x45,
    UriScheme = 0x46,
    Charset = 0x47,
    NaturalLanguage = 0x48,
    MimeMediaType = 0x49,
    MemberAttributeName = 0x4A,
}

/// <summary>IPP operation ids used by the adapter, including the CUPS extensions.</summary>
public enum IppOperation : ushort
{
    PrintJob = 0x0002,
    ValidateJob = 0x0004,
    CancelJob = 0x0008,
    GetJobAttributes = 0x0009,
    GetJobs = 0x000A,
    GetPrinterAttributes = 0x000B,
    CupsGetDefault = 0x4001,
    CupsGetPrinters = 0x4002,
}

/// <summary>One value of an IPP attribute, kept as its wire tag and bytes and decoded on demand.</summary>
public readonly record struct IppValue(IppTag Tag, byte[] Raw)
{
    public static IppValue FromInteger(int value, IppTag tag = IppTag.Integer)
    {
        var bytes = new byte[4];
        BinaryPrimitives.WriteInt32BigEndian(bytes, value);
        return new IppValue(tag, bytes);
    }

    public static IppValue FromBoolean(bool value) => new(IppTag.Boolean, new[] { value ? (byte)1 : (byte)0 });

    public static IppValue FromString(string value, IppTag tag) => new(tag, Encoding.UTF8.GetBytes(value));

    public static IppValue FromResolution(int cross, int feed, bool dpi = true)
    {
        var bytes = new byte[9];
        BinaryPrimitives.WriteInt32BigEndian(bytes, cross);
        BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(4), feed);
        bytes[8] = dpi ? (byte)3 : (byte)4;
        return new IppValue(IppTag.Resolution, bytes);
    }

    public bool IsString => Tag is IppTag.TextWithoutLanguage or IppTag.NameWithoutLanguage or IppTag.Keyword or IppTag.Uri
        or IppTag.UriScheme or IppTag.Charset or IppTag.NaturalLanguage or IppTag.MimeMediaType
        or IppTag.TextWithLanguage or IppTag.NameWithLanguage;

    public string AsString() => Encoding.UTF8.GetString(Raw);

    public int AsInt32() => Raw.Length >= 4 ? BinaryPrimitives.ReadInt32BigEndian(Raw) : 0;

    public bool AsBoolean() => Raw.Length > 0 && Raw[0] != 0;

    /// <summary>Decodes a resolution value (cross feed, feed, unit 3 = dots per inch, 4 = per centimetre).</summary>
    public (int Cross, int Feed, bool Dpi) AsResolution() => Raw.Length >= 9
        ? (BinaryPrimitives.ReadInt32BigEndian(Raw), BinaryPrimitives.ReadInt32BigEndian(Raw.AsSpan(4)), Raw[8] == 3)
        : (0, 0, true);

    public (int Lower, int Upper) AsRange() => Raw.Length >= 8
        ? (BinaryPrimitives.ReadInt32BigEndian(Raw), BinaryPrimitives.ReadInt32BigEndian(Raw.AsSpan(4)))
        : (0, 0);

    public override string ToString() => Tag switch
    {
        IppTag.Integer or IppTag.Enum => AsInt32().ToString(System.Globalization.CultureInfo.InvariantCulture),
        IppTag.Boolean => AsBoolean() ? "true" : "false",
        IppTag.Resolution => $"{AsResolution().Cross}x{AsResolution().Feed}",
        IppTag.RangeOfInteger => $"{AsRange().Lower}..{AsRange().Upper}",
        IppTag.BeginCollection => "(collection)",
        _ when IsString => AsString(),
        _ => $"0x{(byte)Tag:X2}[{Raw.Length}]",
    };
}

public sealed class IppAttribute
{
    public IppAttribute(string name, IppTag tag, params IppValue[] values)
    {
        Name = name ?? throw new ArgumentNullException(nameof(name));
        Tag = tag;
        Values = new List<IppValue>(values);
    }

    public string Name { get; }

    public IppTag Tag { get; }

    public List<IppValue> Values { get; }

    public IppValue First => Values.Count > 0 ? Values[0] : default;
}

public sealed class IppAttributeGroup
{
    public IppAttributeGroup(IppTag tag) => Tag = tag;

    public IppTag Tag { get; }

    public List<IppAttribute> Attributes { get; } = new();

    public IppAttribute? Find(string name) =>
        Attributes.FirstOrDefault(a => string.Equals(a.Name, name, StringComparison.Ordinal));

    public string? GetString(string name) =>
        Find(name) is { Values.Count: > 0 } a && a.First.IsString ? a.First.AsString() : null;

    public int? GetInt32(string name) =>
        Find(name) is { Values.Count: > 0 } a && a.First.Tag is IppTag.Integer or IppTag.Enum ? a.First.AsInt32() : null;

    public bool? GetBoolean(string name) =>
        Find(name) is { Values.Count: > 0 } a && a.First.Tag == IppTag.Boolean ? a.First.AsBoolean() : null;

    public IEnumerable<string> GetStrings(string name) =>
        Find(name)?.Values.Where(v => v.IsString).Select(v => v.AsString()) ?? Enumerable.Empty<string>();
}

/// <summary>An IPP request or response: header, attribute groups, and optional document data.</summary>
public sealed class IppMessage
{
    public byte VersionMajor { get; init; } = 1;

    public byte VersionMinor { get; init; } = 1;

    /// <summary>Gets the operation id of a request or the status code of a response.</summary>
    public ushort Code { get; init; }

    public int RequestId { get; init; } = 1;

    public List<IppAttributeGroup> Groups { get; } = new();

    /// <summary>Gets or sets the document data that follows the attributes of a Print-Job request.</summary>
    public byte[]? Document { get; set; }

    public bool IsSuccess => Code < 0x0100;

    public IppAttributeGroup? Group(IppTag tag) => Groups.FirstOrDefault(g => g.Tag == tag);

    public IEnumerable<IppAttributeGroup> AllGroups(IppTag tag) => Groups.Where(g => g.Tag == tag);
}
