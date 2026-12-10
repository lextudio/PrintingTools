using System.Runtime.InteropServices;
using PrintingTools.Core;

namespace PrintingTools.Windows.Interop;

/// <summary>Turns what a Windows driver says about itself into <see cref="PrintCapabilities"/>.</summary>
internal static class DeviceCapabilityReader
{
    private const double PointsPerTenthMillimetre = 72d / 254d;

    private static readonly (string Name, int Width, int Height)[] CommonPapers =
    {
        ("Letter", 2159, 2794), ("Legal", 2159, 3556), ("Tabloid", 2794, 4318), ("A3", 2970, 4200), ("A4", 2100, 2970), ("A5", 1480, 2100),
    };

    /// <summary>A paper of the driver: its <c>DMPAPER</c> number, its name and its upright size in tenths of a millimetre.</summary>
    internal readonly record struct Paper(short Id, string Name, int Width, int Height);

    public static PrintCapabilities Read(string printerName, in Win32NativeMethods.DEVMODE settings) =>
        Create(
            ReadPapers(printerName),
            settings,
            Win32NativeMethods.DeviceCapabilities(printerName, null, Win32NativeMethods.DC_DUPLEX, IntPtr.Zero, IntPtr.Zero) == 1,
            Win32NativeMethods.DeviceCapabilities(printerName, null, Win32NativeMethods.DC_COLORDEVICE, IntPtr.Zero, IntPtr.Zero) == 1,
            Win32NativeMethods.DeviceCapabilities(printerName, null, Win32NativeMethods.DC_COPIES, IntPtr.Zero, IntPtr.Zero));

    /// <summary>The first entry of every list is the printer's current setting, which the capability model treats as the default.</summary>
    internal static PrintCapabilities Create(
        IReadOnlyList<Paper> papers, in Win32NativeMethods.DEVMODE settings, bool duplex, bool colorDevice, int maxCopies)
    {
        var current = (settings.dmFields & Win32NativeMethods.DM_PAPERSIZE) != 0 ? settings.dmPaperSize : (short)0;
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var sizes = new List<PageMediaSizeInfo>();
        // The current paper goes first, so that it is kept when the driver lists the same size twice.
        foreach (var paper in papers.OrderByDescending(p => p.Id == current))
        {
            if (paper.Width <= 0 || paper.Height <= 0)
            {
                continue;
            }

            // Drivers translate and decorate the names, so common sizes are recognised by their dimensions.
            var common = CommonPapers.FirstOrDefault(c => Math.Abs(c.Width - paper.Width) < 10 && Math.Abs(c.Height - paper.Height) < 10).Name;
            var name = common ?? paper.Name;
            if (!string.IsNullOrWhiteSpace(name) && seen.Add(name))
            {
                sizes.Add(new PageMediaSizeInfo(
                    new PageMediaSize(name, Math.Round(paper.Width * PointsPerTenthMillimetre, 1), Math.Round(paper.Height * PointsPerTenthMillimetre, 1)),
                    isDefault: paper.Id == current));
            }
        }

        var landscape = (settings.dmFields & Win32NativeMethods.DM_ORIENTATION) != 0 && settings.dmOrientation == Win32NativeMethods.DMORIENT_LANDSCAPE;
        var monochrome = (settings.dmFields & Win32NativeMethods.DM_COLOR) != 0 && settings.dmColor == Win32NativeMethods.DMCOLOR_MONOCHROME;
        // Auto asks for nothing, so every printer can do it.
        var colors = !colorDevice ? new[] { ColorMode.Monochrome, ColorMode.Auto }
            : monochrome ? new[] { ColorMode.Monochrome, ColorMode.Color, ColorMode.Auto }
            : new[] { ColorMode.Color, ColorMode.Monochrome, ColorMode.Auto };

        return new PrintCapabilities(
            sizes.Count > 0 ? sizes : PrintCapabilities.CreateDefault().PageMediaSizes,
            landscape ? new[] { PageOrientation.Landscape, PageOrientation.Portrait } : new[] { PageOrientation.Portrait, PageOrientation.Landscape },
            duplex ? DuplexingSupport.LongEdge | DuplexingSupport.ShortEdge : DuplexingSupport.None,
            colors,
            Enumerable.Range(1, Math.Clamp(maxCopies, 1, 999)).ToArray());
    }

    private static unsafe IReadOnlyList<Paper> ReadPapers(string printerName)
    {
        const int nameLength = 64;
        var count = Win32NativeMethods.DeviceCapabilities(printerName, null, Win32NativeMethods.DC_PAPERS, IntPtr.Zero, IntPtr.Zero);
        if (count <= 0
            || Win32NativeMethods.DeviceCapabilities(printerName, null, Win32NativeMethods.DC_PAPERNAMES, IntPtr.Zero, IntPtr.Zero) != count
            || Win32NativeMethods.DeviceCapabilities(printerName, null, Win32NativeMethods.DC_PAPERSIZE, IntPtr.Zero, IntPtr.Zero) != count)
        {
            return Array.Empty<Paper>();
        }

        var ids = new short[count];
        var names = new char[count * nameLength];
        var sizes = new int[count * 2];
        fixed (short* idBuffer = ids)
        fixed (char* nameBuffer = names)
        fixed (int* sizeBuffer = sizes)
        {
            if (Win32NativeMethods.DeviceCapabilities(printerName, null, Win32NativeMethods.DC_PAPERS, (IntPtr)idBuffer, IntPtr.Zero) != count
                || Win32NativeMethods.DeviceCapabilities(printerName, null, Win32NativeMethods.DC_PAPERNAMES, (IntPtr)nameBuffer, IntPtr.Zero) != count
                || Win32NativeMethods.DeviceCapabilities(printerName, null, Win32NativeMethods.DC_PAPERSIZE, (IntPtr)sizeBuffer, IntPtr.Zero) != count)
            {
                return Array.Empty<Paper>();
            }
        }

        return Enumerable.Range(0, count)
            .Select(i => new Paper(ids[i], new string(names, i * nameLength, nameLength).Split('\0')[0].Trim(), sizes[i * 2], sizes[i * 2 + 1]))
            .ToArray();
    }
}
