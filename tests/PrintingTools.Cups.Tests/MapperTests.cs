using PrintingTools.Core;
using PrintingTools.Cups.Ipp;
using Xunit;

namespace PrintingTools.Cups.Tests;

public class MapperTests
{
    private static IppAttribute Strings(string name, IppTag tag, params string[] values) =>
        new(name, tag, values.Select(v => IppValue.FromString(v, tag)).ToArray());

    private static IppAttributeGroup PrinterGroup()
    {
        var g = new IppAttributeGroup(IppTag.PrinterAttributes);
        g.Attributes.Add(Strings("printer-name", IppTag.NameWithoutLanguage, "office"));
        g.Attributes.Add(Strings("printer-info", IppTag.TextWithoutLanguage, "Office Laser"));
        g.Attributes.Add(Strings("printer-location", IppTag.TextWithoutLanguage, "2nd floor"));
        g.Attributes.Add(Strings("device-uri", IppTag.Uri, "usb://Vendor/Model"));
        g.Attributes.Add(new IppAttribute("printer-state", IppTag.Enum, IppValue.FromInteger(3, IppTag.Enum)));
        g.Attributes.Add(new IppAttribute("printer-is-accepting-jobs", IppTag.Boolean, IppValue.FromBoolean(true)));
        g.Attributes.Add(Strings("printer-state-reasons", IppTag.Keyword, "none"));
        g.Attributes.Add(Strings("media-supported", IppTag.Keyword, "na_letter_8.5x11in", "iso_a4_210x297mm", "na_index-4x6_4x6in", "om_weird-name", "iso_a4_210x297mm"));
        g.Attributes.Add(Strings("media-default", IppTag.Keyword, "iso_a4_210x297mm"));
        g.Attributes.Add(Strings("sides-supported", IppTag.Keyword, "one-sided", "two-sided-long-edge"));
        g.Attributes.Add(Strings("print-color-mode-supported", IppTag.Keyword, "color", "monochrome"));
        g.Attributes.Add(Strings("print-color-mode-default", IppTag.Keyword, "monochrome"));
        g.Attributes.Add(new IppAttribute("copies-supported", IppTag.RangeOfInteger, new IppValue(IppTag.RangeOfInteger, new byte[] { 0, 0, 0, 1, 0, 0, 0x27, 0x0F })));
        g.Attributes.Add(new IppAttribute("orientation-requested-supported", IppTag.Enum,
            IppValue.FromInteger(3, IppTag.Enum), IppValue.FromInteger(4, IppTag.Enum), IppValue.FromInteger(5, IppTag.Enum), IppValue.FromInteger(6, IppTag.Enum)));
        g.Attributes.Add(Strings("document-format-supported", IppTag.MimeMediaType, "application/pdf", "application/octet-stream"));
        return g;
    }

    [Theory]
    [InlineData("na_letter_8.5x11in", "Letter", 612, 792)]
    [InlineData("iso_a4_210x297mm", "A4", 595.3, 841.9)]
    [InlineData("na_legal_8.5x14in", "Legal", 612, 1008)]
    [InlineData("na_index-4x6_4x6in", "index-4x6", 288, 432)]
    [InlineData("custom_100x200mm_100x200mm", "custom_100x200mm_100x200mm", 283.5, 566.9)]
    public void ParsesPwgMediaNamesIntoPointSizes(string media, string name, double width, double height)
    {
        Assert.True(CupsAttributeMapper.TryParseMediaName(media, out var size));
        Assert.Equal(name, size.Name);
        Assert.Equal(width, size.Width, 1);
        Assert.Equal(height, size.Height, 1);
    }

    [Theory]
    [InlineData("om_weird-name")]
    [InlineData("letter")]
    [InlineData("na_x_axbin")]
    [InlineData("na_letter_0x11in")]
    public void RejectsMediaNamesThatAreNotSelfDescribing(string media) =>
        Assert.False(CupsAttributeMapper.TryParseMediaName(media, out _));

    [Fact]
    public void CapabilitiesCoverMediaSidesColorCopiesAndOrientation()
    {
        var capabilities = CupsAttributeMapper.ToCapabilities(PrinterGroup());

        Assert.Equal(new[] { "Letter", "A4", "index-4x6" }, capabilities.PageMediaSizes.Select(m => m.Size.Name)); // duplicates and unparsable names dropped
        Assert.Equal("A4", capabilities.GetDefaultPageMediaSize()!.Name);
        Assert.Equal("iso_a4_210x297mm", capabilities.PageMediaSizes[1].Metadata["IppMedia"]);
        Assert.Equal(DuplexingSupport.LongEdge, capabilities.Duplexing);
        Assert.Equal(new[] { ColorMode.Monochrome, ColorMode.Color }, capabilities.ColorModes); // the queue default comes first
        Assert.Equal(99, capabilities.SupportedCopyCounts.Count);                               // 1..9999 is capped for UI use
        Assert.Equal(new[] { PageOrientation.Portrait, PageOrientation.Landscape }, capabilities.Orientations);
        Assert.Equal("application/pdf,application/octet-stream", capabilities.Extensions["DocumentFormats"]);
    }

    [Fact]
    public void CapabilitiesFallBackToSensibleDefaultsForAnEmptyAnswer()
    {
        var capabilities = CupsAttributeMapper.ToCapabilities(new IppAttributeGroup(IppTag.PrinterAttributes));

        Assert.NotEmpty(capabilities.PageMediaSizes);
        Assert.Equal(DuplexingSupport.None, capabilities.Duplexing);
        Assert.Equal(new[] { ColorMode.Auto }, capabilities.ColorModes);
        Assert.Equal(new[] { 1 }, capabilities.SupportedCopyCounts);
    }

    [Fact]
    public void PrinterInfoReflectsStateReasonsDefaultAndLocality()
    {
        var info = CupsAttributeMapper.ToPrinterInfo(PrinterGroup(), "office");
        Assert.Equal("office", info.Id.Value);
        Assert.Equal("Office Laser", info.Name);
        Assert.True(info.IsDefault);
        Assert.True(info.IsOnline);
        Assert.True(info.IsLocal);
        Assert.Equal("2nd floor", info.Attributes["Location"]);
        Assert.Equal("idle", info.Attributes["State"]);

        var offline = PrinterGroup();
        offline.Attributes.RemoveAll(a => a.Name is "printer-state-reasons" or "device-uri");
        offline.Attributes.Add(Strings("printer-state-reasons", IppTag.Keyword, "offline-report"));
        offline.Attributes.Add(Strings("device-uri", IppTag.Uri, "ipps://printer.local/ipp/print"));
        var offlineInfo = CupsAttributeMapper.ToPrinterInfo(offline, "other");
        Assert.False(offlineInfo.IsOnline);
        Assert.False(offlineInfo.IsDefault);
        Assert.False(offlineInfo.IsLocal);
    }

    [Fact]
    public void PrinterWithoutANameIsRejected() =>
        Assert.Throws<FormatException>(() => CupsAttributeMapper.ToPrinterInfo(new IppAttributeGroup(IppTag.PrinterAttributes), null));

    [Fact]
    public void TicketBecomesJobAttributesUsingTheQueuesOwnMediaName()
    {
        var capabilities = CupsAttributeMapper.ToCapabilities(PrinterGroup());
        var ticket = new PrintTicketModel(capabilities.PageMediaSizes.First(m => m.Size.Name == "index-4x6").Size)
        {
            Copies = 3,
            Duplex = DuplexingMode.TwoSidedLongEdge,
            Orientation = PageOrientation.Landscape,
            ColorMode = ColorMode.Monochrome,
        };

        var job = CupsAttributeMapper.ToJobAttributes(ticket, capabilities);

        Assert.Equal(3, job.GetInt32("copies"));
        Assert.Equal("two-sided-long-edge", job.GetString("sides"));
        Assert.Equal(4, job.GetInt32("orientation-requested"));
        Assert.Equal("monochrome", job.GetString("print-color-mode"));
        Assert.Equal("na_index-4x6_4x6in", job.GetString("media"));
    }

    [Fact]
    public void AutoColorLeavesTheQueueDefaultAndStandardSizesUseStandardNames()
    {
        var job = CupsAttributeMapper.ToJobAttributes(new PrintTicketModel(CommonPageMediaSizes.A4));
        Assert.Null(job.Find("print-color-mode"));
        Assert.Equal("iso_a4_210x297mm", job.GetString("media"));
        Assert.StartsWith("custom_", CupsAttributeMapper.ToMediaName(new PageMediaSize("odd", 123, 456)));
    }

    [Theory]
    [InlineData(new[] { "application/pdf" }, true)]
    [InlineData(new[] { "application/vnd.cups-raster" }, false)]
    [InlineData(new string[0], true)] // a queue that does not say is given the benefit of the doubt
    public void PdfAcceptanceFollowsTheAdvertisedDocumentFormats(string[] formats, bool expected)
    {
        var g = new IppAttributeGroup(IppTag.PrinterAttributes);
        if (formats.Length > 0)
        {
            g.Attributes.Add(Strings("document-format-supported", IppTag.MimeMediaType, formats));
        }

        Assert.Equal(expected, CupsAttributeMapper.AcceptsPdf(g));
    }
}
