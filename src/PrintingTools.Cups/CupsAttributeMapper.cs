using System.Globalization;
using PrintingTools.Core;
using PrintingTools.Cups.Ipp;

namespace PrintingTools.Cups;

/// <summary>Maps between IPP attributes and the neutral print model (capabilities, ticket, printer info).</summary>
public static class CupsAttributeMapper
{
    /// <summary>The queue attributes requested for discovery.</summary>
    public static readonly string[] PrinterListAttributes =
    {
        "printer-name", "printer-uri-supported", "printer-state", "printer-state-reasons", "printer-is-accepting-jobs",
        "printer-info", "printer-location", "printer-make-and-model", "device-uri", "printer-type", "printer-is-shared",
    };

    /// <summary>The queue attributes requested to build <see cref="PrintCapabilities"/>.</summary>
    public static readonly string[] CapabilityAttributes =
    {
        "media-supported", "media-default", "sides-supported", "sides-default", "print-color-mode-supported",
        "print-color-mode-default", "copies-supported", "orientation-requested-supported", "document-format-supported",
        "printer-resolution-supported", "printer-resolution-default", "printer-state", "printer-is-accepting-jobs",
    };

    private const int PrinterStateIdle = 3;
    private const int PrinterStateProcessing = 4;
    private const double PointsPerInch = 72d;
    private const double PointsPerMillimetre = 72d / 25.4d;

    public static PrinterInfo ToPrinterInfo(IppAttributeGroup printer, string? defaultPrinterName)
    {
        var name = printer.GetString("printer-name") ?? throw new FormatException("A CUPS queue was listed without printer-name.");
        var state = printer.GetInt32("printer-state") ?? PrinterStateIdle;
        var accepting = printer.GetBoolean("printer-is-accepting-jobs") ?? true;
        var reasons = printer.GetStrings("printer-state-reasons").ToArray();
        var offline = reasons.Any(r => r.StartsWith("offline", StringComparison.OrdinalIgnoreCase)
                                       || r.StartsWith("paused", StringComparison.OrdinalIgnoreCase));

        var attributes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        Add(attributes, "Info", printer.GetString("printer-info"));
        Add(attributes, "Location", printer.GetString("printer-location"));
        Add(attributes, "MakeAndModel", printer.GetString("printer-make-and-model"));
        Add(attributes, "DeviceUri", printer.GetString("device-uri"));
        Add(attributes, "PrinterUri", printer.GetStrings("printer-uri-supported").FirstOrDefault());
        attributes["State"] = state switch { PrinterStateIdle => "idle", PrinterStateProcessing => "processing", 5 => "stopped", _ => state.ToString(CultureInfo.InvariantCulture) };
        if (reasons.Length > 0)
        {
            attributes["StateReasons"] = string.Join(",", reasons);
        }

        var deviceUri = printer.GetString("device-uri");
        var isLocal = deviceUri is null || !(deviceUri.StartsWith("ipp://", StringComparison.OrdinalIgnoreCase)
                                             || deviceUri.StartsWith("ipps://", StringComparison.OrdinalIgnoreCase)
                                             || deviceUri.StartsWith("http", StringComparison.OrdinalIgnoreCase)
                                             || deviceUri.StartsWith("socket://", StringComparison.OrdinalIgnoreCase)
                                             || deviceUri.StartsWith("lpd://", StringComparison.OrdinalIgnoreCase));

        return new PrinterInfo(
            new PrinterId(name),
            printer.GetString("printer-info") is { Length: > 0 } info ? info : name,
            isDefault: string.Equals(name, defaultPrinterName, StringComparison.OrdinalIgnoreCase),
            isOnline: accepting && !offline && state != 5,
            isLocal: isLocal,
            attributes: attributes);
    }

    public static PrintCapabilities ToCapabilities(IppAttributeGroup printer)
    {
        var defaultMedia = printer.GetString("media-default");
        var sizes = new List<PageMediaSizeInfo>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var media in printer.GetStrings("media-supported"))
        {
            if (TryParseMediaName(media, out var size) && seen.Add(size.Name))
            {
                sizes.Add(new PageMediaSizeInfo(
                    size,
                    isDefault: string.Equals(media, defaultMedia, StringComparison.OrdinalIgnoreCase),
                    metadata: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["IppMedia"] = media }));
            }
        }

        if (sizes.Count == 0)
        {
            sizes.AddRange(PrintCapabilities.CreateDefault().PageMediaSizes);
        }
        else if (!sizes.Any(s => s.IsDefault))
        {
            // Mark the first listed size as the default when the queue's default is not a size we could parse.
            sizes[0] = new PageMediaSizeInfo(sizes[0].Size, isDefault: true, sizes[0].Metadata);
        }

        var orientations = new List<PageOrientation>();
        foreach (var value in printer.Find("orientation-requested-supported")?.Values ?? new List<IppValue>())
        {
            // 3 portrait, 4 landscape, 5 reverse-landscape, 6 reverse-portrait
            var orientation = value.AsInt32() is 4 or 5 ? PageOrientation.Landscape : PageOrientation.Portrait;
            if (!orientations.Contains(orientation))
            {
                orientations.Add(orientation);
            }
        }

        if (orientations.Count == 0)
        {
            orientations.AddRange(new[] { PageOrientation.Portrait, PageOrientation.Landscape });
        }

        var duplex = DuplexingSupport.None;
        foreach (var sides in printer.GetStrings("sides-supported"))
        {
            duplex |= sides switch
            {
                "two-sided-long-edge" => DuplexingSupport.LongEdge,
                "two-sided-short-edge" => DuplexingSupport.ShortEdge,
                _ => DuplexingSupport.None,
            };
        }

        var colorModes = new List<ColorMode>();
        var defaultColor = printer.GetString("print-color-mode-default");
        foreach (var mode in printer.GetStrings("print-color-mode-supported"))
        {
            var mapped = mode switch { "color" => ColorMode.Color, "monochrome" => ColorMode.Monochrome, "auto" => ColorMode.Auto, _ => (ColorMode?)null };
            if (mapped is { } m && !colorModes.Contains(m))
            {
                colorModes.Add(m);
            }
        }

        if (colorModes.Count == 0)
        {
            colorModes.Add(ColorMode.Auto);
        }
        else if (defaultColor is not null && ParseColorMode(defaultColor) is { } preferred && colorModes.Remove(preferred))
        {
            colorModes.Insert(0, preferred); // the capability model treats the first entry as the default
        }

        var copies = new List<int>();
        if (printer.Find("copies-supported") is { Values.Count: > 0 } copiesAttr)
        {
            var (lower, upper) = copiesAttr.First.Tag == IppTag.RangeOfInteger ? copiesAttr.First.AsRange() : (1, copiesAttr.First.AsInt32());
            // Cap the enumerated list: queues advertise 1..9999 but a UI only needs a sensible range.
            for (var c = Math.Max(1, lower); c <= Math.Min(upper, 99); c++)
            {
                copies.Add(c);
            }
        }

        if (copies.Count == 0)
        {
            copies.Add(1);
        }

        var extensions = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var formats = string.Join(",", printer.GetStrings("document-format-supported"));
        Add(extensions, "DocumentFormats", formats.Length == 0 ? null : formats);
        if (printer.Find("printer-resolution-supported") is { Values.Count: > 0 } resolutions)
        {
            extensions["Resolutions"] = string.Join(",", resolutions.Values.Select(v => v.ToString()));
        }

        return new PrintCapabilities(sizes, orientations, duplex, colorModes, copies, extensions);
    }

    /// <summary>True when the queue advertised <c>application/pdf</c> (or accepts any format).</summary>
    public static bool AcceptsPdf(IppAttributeGroup printer)
    {
        var formats = printer.GetStrings("document-format-supported").ToArray();
        return formats.Length == 0 || formats.Contains("application/pdf", StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>Builds the job-template attributes that a ticket asks for.</summary>
    public static IppAttributeGroup ToJobAttributes(PrintTicketModel ticket, PrintCapabilities? capabilities = null)
    {
        ArgumentNullException.ThrowIfNull(ticket);
        var group = new IppAttributeGroup(IppTag.JobAttributes);
        group.Attributes.Add(new IppAttribute("copies", IppTag.Integer, IppValue.FromInteger(Math.Max(1, ticket.Copies))));
        group.Attributes.Add(new IppAttribute("sides", IppTag.Keyword, IppValue.FromString(ticket.Duplex switch
        {
            DuplexingMode.TwoSidedLongEdge => "two-sided-long-edge",
            DuplexingMode.TwoSidedShortEdge => "two-sided-short-edge",
            _ => "one-sided",
        }, IppTag.Keyword)));
        group.Attributes.Add(new IppAttribute("orientation-requested", IppTag.Enum,
            IppValue.FromInteger(ticket.Orientation == PageOrientation.Landscape ? 4 : 3, IppTag.Enum)));
        if (ticket.ColorMode != ColorMode.Auto)
        {
            group.Attributes.Add(new IppAttribute("print-color-mode", IppTag.Keyword,
                IppValue.FromString(ticket.ColorMode == ColorMode.Monochrome ? "monochrome" : "color", IppTag.Keyword)));
        }

        group.Attributes.Add(new IppAttribute("media", IppTag.Keyword,
            IppValue.FromString(ToMediaName(ticket.PageMediaSize, capabilities), IppTag.Keyword)));

        return group;
    }

    /// <summary>
    /// Returns the PWG media name for a size: the queue's own name when the capabilities list an equal size
    /// (for example <c>na_index-4x6_4x6in</c>), else a standard name (<c>na_letter_8.5x11in</c>), else a custom name.
    /// </summary>
    public static string ToMediaName(PageMediaSize size, PrintCapabilities? capabilities = null)
    {
        ArgumentNullException.ThrowIfNull(size);

        var w = ToPoints(size.Width, size.Unit);
        var h = ToPoints(size.Height, size.Unit);

        if (capabilities is not null)
        {
            foreach (var info in capabilities.PageMediaSizes)
            {
                if (info.Metadata.TryGetValue("IppMedia", out var ipp)
                    && Math.Abs(ToPoints(info.Size.Width, info.Size.Unit) - w) < 2
                    && Math.Abs(ToPoints(info.Size.Height, info.Size.Unit) - h) < 2)
                {
                    return ipp;
                }
            }
        }

        foreach (var (name, width, height) in KnownMedia)
        {
            if (Math.Abs(w - width) < 2 && Math.Abs(h - height) < 2)
            {
                return name;
            }
        }

        var mmW = Math.Round(w / PointsPerMillimetre, 1);
        var mmH = Math.Round(h / PointsPerMillimetre, 1);
        return string.Create(CultureInfo.InvariantCulture, $"custom_{mmW}x{mmH}mm_{mmW}x{mmH}mm");
    }

    /// <summary>Parses PWG self-describing media names: <c>na_letter_8.5x11in</c>, <c>iso_a4_210x297mm</c>, <c>custom_100x200mm_100x200mm</c>.</summary>
    public static bool TryParseMediaName(string media, out PageMediaSize size)
    {
        size = null!;
        var parts = media.Split('_');
        if (parts.Length < 2)
        {
            return false;
        }

        var dimensions = parts[^1];
        string unit;
        if (dimensions.EndsWith("mm", StringComparison.Ordinal))
        {
            unit = "mm";
        }
        else if (dimensions.EndsWith("in", StringComparison.Ordinal))
        {
            unit = "in";
        }
        else
        {
            return false;
        }

        var numbers = dimensions[..^unit.Length].Split('x');
        if (numbers.Length != 2
            || !double.TryParse(numbers[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var w)
            || !double.TryParse(numbers[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var h)
            || w <= 0 || h <= 0)
        {
            return false;
        }

        var scale = unit == "mm" ? PointsPerMillimetre : PointsPerInch;
        // Display name: the middle part ("letter", "a4"), or the full name for custom sizes.
        var display = parts.Length >= 3 && !parts[0].Equals("custom", StringComparison.OrdinalIgnoreCase)
            ? string.Join(' ', parts[1..^1])
            : media;
        size = new PageMediaSize(FriendlyMediaName(display), Math.Round(w * scale, 1), Math.Round(h * scale, 1));
        return true;
    }

    private static string FriendlyMediaName(string display) => display.ToLowerInvariant() switch
    {
        "letter" => "Letter",
        "legal" => "Legal",
        "ledger" or "tabloid" => "Tabloid",
        "a4" => "A4",
        "a3" => "A3",
        "a5" => "A5",
        "b5" => "B5",
        var other => other,
    };

    private static readonly (string Name, double Width, double Height)[] KnownMedia =
    {
        ("na_letter_8.5x11in", 612, 792),
        ("na_legal_8.5x14in", 612, 1008),
        ("na_ledger_11x17in", 792, 1224),
        ("iso_a4_210x297mm", 595.3, 841.9),
        ("iso_a3_297x420mm", 841.9, 1190.6),
        ("iso_a5_148x210mm", 419.5, 595.3),
        ("iso_b5_176x250mm", 498.9, 708.7),
    };

    private static double ToPoints(double value, string unit) => unit.ToLowerInvariant() switch
    {
        "mm" or "millimeters" => value * PointsPerMillimetre,
        "in" or "inches" => value * PointsPerInch,
        "dip" or "pixels" or "px" => value * 0.75,
        _ => value, // "Points"
    };

    private static ColorMode? ParseColorMode(string mode) => mode switch
    {
        "color" => ColorMode.Color,
        "monochrome" => ColorMode.Monochrome,
        "auto" => ColorMode.Auto,
        _ => null,
    };

    private static void Add(IDictionary<string, string> target, string key, string? value)
    {
        if (!string.IsNullOrWhiteSpace(value))
        {
            target[key] = value;
        }
    }
}
