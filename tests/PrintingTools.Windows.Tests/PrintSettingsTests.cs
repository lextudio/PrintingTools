using System.Runtime.InteropServices;
using System.Text;
using System.Xml.Linq;
using PrintingTools.Core;
using PrintingTools.Windows.Interop;
using Xunit;
using Paper = PrintingTools.Windows.Interop.DeviceCapabilityReader.Paper;

namespace PrintingTools.Windows.Tests;

public class PrintSettingsTests
{
    private static readonly XNamespace Psf = "http://schemas.microsoft.com/windows/2003/08/printing/printschemaframework";

    [Fact]
    public void TicketCarriesEverySetting()
    {
        var root = Parse(new PrintTicketModel(CommonPageMediaSizes.A4)
        {
            Copies = 3,
            Duplex = DuplexingMode.TwoSidedShortEdge,
            Orientation = PageOrientation.Landscape,
            ColorMode = ColorMode.Monochrome,
        });

        Assert.Equal(Psf + "PrintTicket", root.Name);
        Assert.Equal("1", root.Attribute("version")?.Value);
        Assert.Equal("3", root.Elements(Psf + "ParameterInit").Single(p => p.Attribute("name")?.Value == "psk:JobCopiesAllDocuments").Value);
        Assert.Equal("psk:TwoSidedShortEdge", OptionName(root, "JobDuplexAllDocumentsContiguously"));
        Assert.Equal("psk:Landscape", OptionName(root, "PageOrientation"));
        Assert.Equal("psk:Monochrome", OptionName(root, "PageOutputColor"));
        // The paper stays upright; the orientation turns the page on it.
        Assert.Equal("psk:ISOA4", OptionName(root, "PageMediaSize"));
        Assert.Equal(new[] { "210000", "297000" }, MediaSize(root));
    }

    [Fact]
    public void TicketLeavesAutomaticColourToThePrinterAndDescribesUnknownPaperBySize()
    {
        var root = Parse(new PrintTicketModel(new PageMediaSize("Label", 100, 50, "mm")));

        Assert.DoesNotContain(root.Elements(Psf + "Feature"), f => f.Attribute("name")?.Value == "psk:PageOutputColor");
        Assert.Null(OptionName(root, "PageMediaSize"));
        Assert.Equal(new[] { "100000", "50000" }, MediaSize(root));
    }

    [Fact]
    public void CapabilitiesUseCommonPaperNamesAndStartWithTheCurrentSettings()
    {
        var settings = new Win32NativeMethods.DEVMODE
        {
            dmFields = Win32NativeMethods.DM_PAPERSIZE | Win32NativeMethods.DM_COLOR,
            dmPaperSize = 9,
            dmColor = Win32NativeMethods.DMCOLOR_MONOCHROME,
        };
        var capabilities = DeviceCapabilityReader.Create(
            new[] { new Paper(1, "Lettre US", 2159, 2794), new Paper(9, "A4 210 x 297 mm", 2100, 2970), new Paper(300, "Label", 1000, 500), new Paper(301, "Broken", 0, 0) },
            settings, duplex: true, colorDevice: true, maxCopies: 99);

        Assert.Equal(new[] { "A4", "Letter", "Label" }, capabilities.PageMediaSizes.Select(s => s.Size.Name));
        Assert.Equal("A4", capabilities.GetDefaultPageMediaSize()?.Name);
        Assert.Equal(283.5, capabilities.PageMediaSizes[2].Size.Width);
        Assert.Equal(ColorMode.Monochrome, capabilities.GetDefaultColorMode());

        // What an app asks for survives, where it used to be reduced to the printer's current settings.
        var merged = new PrintTicketModel(CommonPageMediaSizes.Letter) { Copies = 5, Duplex = DuplexingMode.TwoSidedLongEdge }.MergeWithCapabilities(capabilities);
        Assert.Empty(merged.Warnings);
        Assert.Equal(5, merged.Copies);
    }

    [Fact]
    public void CapabilitiesOfASimplePrinter()
    {
        var capabilities = DeviceCapabilityReader.Create(Array.Empty<Paper>(), default, duplex: false, colorDevice: false, maxCopies: -1);

        Assert.NotEmpty(capabilities.PageMediaSizes);
        Assert.Equal(DuplexingSupport.None, capabilities.Duplexing);
        Assert.DoesNotContain(ColorMode.Color, capabilities.ColorModes);
        Assert.Equal(new[] { 1 }, capabilities.SupportedCopyCounts);
    }

    [Fact]
    public void DialogStartsWithTheTicketAndReturnsWhatTheUserChose()
    {
        var session = CreateSession(new PrintTicketModel { Copies = 2, Duplex = DuplexingMode.TwoSidedLongEdge, Orientation = PageOrientation.Landscape });
        var devMode = default(Win32NativeMethods.DEVMODE);
        Win32PrintAdapter.ApplyTicketToDevMode(session.Ticket, ref devMode);
        Assert.Equal(2, devMode.dmCopies);
        Assert.Equal(2, devMode.dmDuplex); // DMDUP_VERTICAL: long edge
        Assert.Equal(2, devMode.dmOrientation);

        devMode.dmCopies = 4;
        devMode.dmDuplex = 3; // DMDUP_HORIZONTAL: short edge
        devMode.dmOrientation = 1;
        Win32PrintAdapter.ApplyDevModeToSession(session, devMode);
        Assert.Equal(4, session.Ticket.Copies);
        Assert.Equal(DuplexingMode.TwoSidedShortEdge, session.Ticket.Duplex);
        Assert.Equal(PageOrientation.Landscape, session.Ticket.Orientation);
    }

    [Fact]
    public void PrintersAreFoundByNameAndUnlistedOnesKeepTheirs()
    {
        var printers = new[] { new PrinterInfo("Default", "Default", isDefault: true), new PrinterInfo("Office", "Office") };
        Assert.Same(printers[1], Win32PrintAdapter.FindPrinter(printers, "office"));
        Assert.Equal(@"\\server\color", Win32PrintAdapter.FindPrinter(printers, @"\\server\color").Name);
    }

    [Theory]
    [InlineData(87, 0u, PrintJobEventKind.Completed)]
    [InlineData(87, 4u, PrintJobEventKind.Cancelled)]
    [InlineData(5, 0u, PrintJobEventKind.Unknown)]
    public void AJobThatTheSpoolerForgotHasEnded(int error, uint lastStatus, PrintJobEventKind expected)
    {
        var session = CreateSession(new PrintTicketModel());
        var kinds = new List<PrintJobEventKind>();
        session.JobStatusChanged += (_, e) => kinds.Add(e.Kind);
        Win32PrintAdapter.ReportLostJob(session, "Office", 7, error, lastStatus);
        Assert.Equal(new[] { expected }, kinds);
    }

    /// <summary>The offsets in the Windows headers for 64-bit processes; a wrong order reads the status from another field.</summary>
    [Fact]
    public void NativeStructuresMatchTheWindowsHeaders()
    {
        Assert.Equal(220, Marshal.SizeOf<Win32NativeMethods.DEVMODE>());
        Assert.Equal(72, (int)Marshal.OffsetOf<Win32NativeMethods.DEVMODE>("dmFields"));
        Assert.Equal(94, (int)Marshal.OffsetOf<Win32NativeMethods.DEVMODE>("dmDuplex"));
        if (IntPtr.Size == 8)
        {
            Assert.Equal(104, (int)Marshal.OffsetOf<Win32NativeMethods.JOB_INFO_2>("Status"));
            Assert.Equal(124, (int)Marshal.OffsetOf<Win32NativeMethods.JOB_INFO_2>("TotalPages"));
            Assert.Equal(152, (int)Marshal.OffsetOf<Win32NativeMethods.JOB_INFO_2>("PagesPrinted"));
        }
    }

    private static PrintSession CreateSession(PrintTicketModel ticket)
    {
        return new PrintSession(new PrintSessionBuilder().AddContent(new BlankPageContent(new Core.Geometry.Size(10, 10))).Build().Document, new PrintOptions(), ticket: ticket);
    }

    private static XElement Parse(PrintTicketModel ticket) => XDocument.Parse(Encoding.UTF8.GetString(PrintTicketXml.Create(ticket))).Root!;

    private static XElement OptionOf(XElement root, string feature) =>
        root.Elements(Psf + "Feature").Single(f => f.Attribute("name")?.Value == "psk:" + feature).Elements(Psf + "Option").Single();

    private static string? OptionName(XElement root, string feature) => OptionOf(root, feature).Attribute("name")?.Value;

    private static IEnumerable<string> MediaSize(XElement root) => OptionOf(root, "PageMediaSize").Elements(Psf + "ScoredProperty").Select(p => p.Value);
}
