using PrintingTools.Cups.Ipp;
using Xunit;

namespace PrintingTools.Cups.Tests;

public class IppCodecTests
{
    private static IppMessage Sample()
    {
        var message = new IppMessage { Code = 0x000B, RequestId = 42 };
        var operation = new IppAttributeGroup(IppTag.OperationAttributes);
        operation.Attributes.Add(new IppAttribute("attributes-charset", IppTag.Charset, IppValue.FromString("utf-8", IppTag.Charset)));
        operation.Attributes.Add(new IppAttribute("requested-attributes", IppTag.Keyword,
            IppValue.FromString("media-supported", IppTag.Keyword), IppValue.FromString("sides-supported", IppTag.Keyword)));
        message.Groups.Add(operation);
        var printer = new IppAttributeGroup(IppTag.PrinterAttributes);
        printer.Attributes.Add(new IppAttribute("copies-supported", IppTag.RangeOfInteger, new IppValue(IppTag.RangeOfInteger, new byte[] { 0, 0, 0, 1, 0, 0, 0x27, 0x0F })));
        printer.Attributes.Add(new IppAttribute("printer-is-accepting-jobs", IppTag.Boolean, IppValue.FromBoolean(true)));
        printer.Attributes.Add(new IppAttribute("printer-resolution-default", IppTag.Resolution, IppValue.FromResolution(600, 300)));
        printer.Attributes.Add(new IppAttribute("printer-state", IppTag.Enum, IppValue.FromInteger(3, IppTag.Enum)));
        message.Groups.Add(printer);
        return message;
    }

    [Fact]
    public void EncodeThenDecodeRoundTripsGroupsValuesAndMultiValuedAttributes()
    {
        var decoded = IppCodec.Decode(IppCodec.Encode(Sample()));

        Assert.Equal(0x000B, decoded.Code);
        Assert.Equal(42, decoded.RequestId);
        Assert.Equal(2, decoded.Groups.Count);
        var requested = decoded.Groups[0].Find("requested-attributes")!;
        Assert.Equal(new[] { "media-supported", "sides-supported" }, requested.Values.Select(v => v.AsString()));
        var printer = decoded.Group(IppTag.PrinterAttributes)!;
        Assert.Equal((1, 9999), printer.Find("copies-supported")!.First.AsRange());
        Assert.True(printer.GetBoolean("printer-is-accepting-jobs"));
        Assert.Equal((600, 300, true), printer.Find("printer-resolution-default")!.First.AsResolution());
        Assert.Equal(3, printer.GetInt32("printer-state"));
        Assert.Null(decoded.Document);
    }

    [Fact]
    public void DocumentBytesAfterTheAttributesSurviveARoundTrip()
    {
        var message = Sample();
        message.Document = new byte[] { 0x25, 0x50, 0x44, 0x46, 0x2D };

        var decoded = IppCodec.Decode(IppCodec.Encode(message));

        Assert.Equal(new byte[] { 0x25, 0x50, 0x44, 0x46, 0x2D }, decoded.Document);
    }

    [Fact]
    public void CollectionsAreKeptAsOpaqueValuesAndTheirMembersAreSkipped()
    {
        // printer-attributes group; "media-col-default" = collection { member "media-size" = collection { x-dimension, y-dimension } },
        // followed by a plain attribute that must still be read.
        var bytes = new List<byte> { 1, 1, 0, 0, 0, 0, 0, 1 };
        void Tag(byte tag, string name, byte[] value)
        {
            bytes.Add(tag);
            bytes.AddRange(new byte[] { 0, (byte)name.Length });
            bytes.AddRange(System.Text.Encoding.ASCII.GetBytes(name));
            bytes.AddRange(new byte[] { 0, (byte)value.Length });
            bytes.AddRange(value);
        }

        bytes.Add(0x04); // printer-attributes-tag
        Tag((byte)IppTag.BeginCollection, "media-col-default", Array.Empty<byte>());
        Tag((byte)IppTag.MemberAttributeName, "", System.Text.Encoding.ASCII.GetBytes("media-size"));
        Tag((byte)IppTag.BeginCollection, "", Array.Empty<byte>());
        Tag((byte)IppTag.MemberAttributeName, "", System.Text.Encoding.ASCII.GetBytes("x-dimension"));
        Tag((byte)IppTag.Integer, "", new byte[] { 0, 0, 0x21, 0x34 });
        Tag((byte)IppTag.EndCollection, "", Array.Empty<byte>());
        Tag((byte)IppTag.EndCollection, "", Array.Empty<byte>());
        Tag((byte)IppTag.NameWithoutLanguage, "printer-name", System.Text.Encoding.UTF8.GetBytes("office"));
        bytes.Add(0x03);

        var decoded = IppCodec.Decode(bytes.ToArray());
        var printer = decoded.Group(IppTag.PrinterAttributes)!;

        Assert.Equal("(collection)", printer.Find("media-col-default")!.First.ToString());
        Assert.Single(printer.Find("media-col-default")!.Values);
        Assert.Equal("office", printer.GetString("printer-name"));
        Assert.Equal(2, printer.Attributes.Count);
    }

    [Fact]
    public void TruncatedOrMalformedMessagesThrowFormatException()
    {
        var good = IppCodec.Encode(Sample());
        Assert.Throws<FormatException>(() => IppCodec.Decode(good.AsSpan(0, 5)));
        Assert.Throws<FormatException>(() => IppCodec.Decode(good.AsSpan(0, good.Length - 1)));          // end-of-attributes missing
        Assert.Throws<FormatException>(() => IppCodec.Decode(good.AsSpan(0, 40)));                          // cut inside a value

        var valueBeforeGroup = new byte[] { 1, 1, 0, 0, 0, 0, 0, 1, (byte)IppTag.Integer, 0, 1, (byte)'x', 0, 4, 0, 0, 0, 1, 3 };
        Assert.Throws<FormatException>(() => IppCodec.Decode(valueBeforeGroup));
    }

    [Fact]
    public void StatusAndSuccessAreDerivedFromTheCode()
    {
        Assert.True(new IppMessage { Code = 0x0000 }.IsSuccess);
        Assert.True(new IppMessage { Code = 0x0001 }.IsSuccess); // successful-ok-ignored-or-substituted-attributes
        Assert.False(new IppMessage { Code = 0x0400 }.IsSuccess);
    }
}
