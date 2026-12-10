using System.Globalization;
using System.Text;
using System.Xml.Linq;
using PrintingTools.Core;

namespace PrintingTools.Windows.Interop;

/// <summary>Writes a <see cref="PrintTicketModel"/> as a Print Schema print ticket, which is what Windows print jobs take.</summary>
internal static class PrintTicketXml
{
    private const double MicronsPerPoint = 25400d / 72d;
    private static readonly XNamespace Psf = "http://schemas.microsoft.com/windows/2003/08/printing/printschemaframework";
    private static readonly XNamespace Xsi = "http://www.w3.org/2001/XMLSchema-instance";

    // Public Print Schema names and sizes in microns.
    private static readonly (string Name, int Width, int Height)[] KnownMedia =
    {
        ("NorthAmericaLetter", 215900, 279400),
        ("NorthAmericaLegal", 215900, 355600),
        ("NorthAmericaTabloid", 279400, 431800),
        ("ISOA3", 297000, 420000),
        ("ISOA4", 210000, 297000),
        ("ISOA5", 148000, 210000),
    };

    /// <summary>
    /// Creates the ticket of a whole job. <see cref="ColorMode.Auto"/> leaves the colour to the printer's own settings, like
    /// everything that the model does not have.
    /// </summary>
    public static byte[] Create(PrintTicketModel ticket)
    {
        var root = new XElement(Psf + "PrintTicket",
            new XAttribute(XNamespace.Xmlns + "psf", Psf.NamespaceName),
            new XAttribute(XNamespace.Xmlns + "psk", "http://schemas.microsoft.com/windows/2003/08/printing/printschemakeywords"),
            new XAttribute(XNamespace.Xmlns + "xsi", Xsi.NamespaceName),
            new XAttribute(XNamespace.Xmlns + "xsd", "http://www.w3.org/2001/XMLSchema"),
            new XAttribute("version", "1"),
            new XElement(Psf + "ParameterInit", new XAttribute("name", "psk:JobCopiesAllDocuments"), Integer(Math.Max(1, ticket.Copies))),
            Feature("JobDuplexAllDocumentsContiguously", Option(ticket.Duplex switch
            {
                DuplexingMode.TwoSidedLongEdge => "TwoSidedLongEdge",
                DuplexingMode.TwoSidedShortEdge => "TwoSidedShortEdge",
                _ => "OneSided",
            })),
            Feature("PageMediaSize", Media(ticket.PageMediaSize)),
            Feature("PageOrientation", Option(ticket.Orientation == PageOrientation.Landscape ? "Landscape" : "Portrait")));
        if (ticket.ColorMode != ColorMode.Auto)
        {
            root.Add(Feature("PageOutputColor", Option(ticket.ColorMode == ColorMode.Monochrome ? "Monochrome" : "Color")));
        }

        using var stream = new MemoryStream();
        using (var writer = new StreamWriter(stream, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false), leaveOpen: true))
        {
            new XDocument(new XDeclaration("1.0", "UTF-8", null), root).Save(writer, SaveOptions.DisableFormatting);
        }

        return stream.ToArray();
    }

    private static XElement Media(PageMediaSize size)
    {
        var width = ToMicrons(size.Width, size.Unit);
        var height = ToMicrons(size.Height, size.Unit);
        var known = KnownMedia.FirstOrDefault(m => Math.Abs(m.Width - width) < 1000 && Math.Abs(m.Height - height) < 1000);

        // Without a public name the driver finds its own paper by the size.
        var option = known.Name is null ? new XElement(Psf + "Option") : Option(known.Name);
        option.Add(
            new XElement(Psf + "ScoredProperty", new XAttribute("name", "psk:MediaSizeWidth"), Integer(known.Name is null ? width : known.Width)),
            new XElement(Psf + "ScoredProperty", new XAttribute("name", "psk:MediaSizeHeight"), Integer(known.Name is null ? height : known.Height)));
        return option;
    }

    private static int ToMicrons(double value, string unit) => (int)Math.Round(unit.ToLowerInvariant() switch
    {
        "mm" or "millimeters" => value * 1000,
        "in" or "inches" => value * 25400,
        "dip" or "pixels" or "px" => value * 25400 / 96,
        _ => value * MicronsPerPoint,
    });

    private static XElement Feature(string name, XElement option) => new(Psf + "Feature", new XAttribute("name", "psk:" + name), option);

    private static XElement Option(string name) => new(Psf + "Option", new XAttribute("name", "psk:" + name));

    private static XElement Integer(int value) =>
        new(Psf + "Value", new XAttribute(Xsi + "type", "xsd:integer"), value.ToString(CultureInfo.InvariantCulture));
}
