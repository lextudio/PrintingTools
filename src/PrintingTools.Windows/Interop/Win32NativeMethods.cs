using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using System.Text;

namespace PrintingTools.Windows.Interop;

#pragma warning disable CS0649
internal static partial class Win32NativeMethods
{
    private const string WinSpool = "winspool.drv";

    [Flags]
    internal enum PrinterEnumFlags : uint
    {
        PRINTER_ENUM_LOCAL = 0x00000002,
        PRINTER_ENUM_CONNECTIONS = 0x00000004,
        PRINTER_ENUM_NETWORK = 0x00000040
    }

    [Flags]
    internal enum PrinterAttributes : uint
    {
        PRINTER_ATTRIBUTE_NETWORK = 0x00000010,
        PRINTER_ATTRIBUTE_WORK_OFFLINE = 0x00000400,
        PRINTER_ATTRIBUTE_SHAREABLE = 0x00008000
    }

    [Flags]
    internal enum PrinterStatus : uint
    {
        PRINTER_STATUS_PAUSED = 0x00000001,
        PRINTER_STATUS_OFFLINE = 0x00000080,
        PRINTER_STATUS_NOT_AVAILABLE = 0x00001000,
        PRINTER_STATUS_SERVER_OFFLINE = 0x02000000
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct PRINTER_INFO_2
    {
        public string? pServerName;
        public string? pPrinterName;
        public string? pShareName;
        public string? pPortName;
        public string? pDriverName;
        public string? pComment;
        public string? pLocation;
        public IntPtr pDevMode;
        public string? pSepFile;
        public string? pPrintProcessor;
        public string? pDatatype;
        public string? pParameters;
        public IntPtr pSecurityDescriptor;
        public uint Attributes;
        public uint Priority;
        public uint DefaultPriority;
        public uint StartTime;
        public uint UntilTime;
        public uint Status;
        public uint cJobs;
        public uint AveragePPM;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    internal unsafe struct DEVMODE
    {
        public const int CCHDEVICENAME = 32;
        public const int CCHFORMNAME = 32;

        public fixed char dmDeviceName[CCHDEVICENAME];
        public ushort dmSpecVersion;
        public ushort dmDriverVersion;
        public ushort dmSize;
        public ushort dmDriverExtra;
        public uint dmFields;
        public short dmOrientation;
        public short dmPaperSize;
        public short dmPaperLength;
        public short dmPaperWidth;
        public short dmScale;
        public short dmCopies;
        public short dmDefaultSource;
        public short dmPrintQuality;
        public short dmColor;
        public short dmDuplex;
        public short dmYResolution;
        public short dmTTOption;
        public short dmCollate;
        public fixed char dmFormName[CCHFORMNAME];
        public ushort dmLogPixels;
        public uint dmBitsPerPel;
        public uint dmPelsWidth;
        public uint dmPelsHeight;
        public uint dmDisplayFlags;
        public uint dmDisplayFrequency;
        public uint dmICMMethod;
        public uint dmICMIntent;
        public uint dmMediaType;
        public uint dmDitherType;
        public uint dmReserved1;
        public uint dmReserved2;
        public uint dmPanningWidth;
        public uint dmPanningHeight;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct PRINTPAGERANGE
    {
        public uint nFromPage;
        public uint nToPage;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct DEVNAMES
    {
        public ushort wDriverOffset;
        public ushort wDeviceOffset;
        public ushort wOutputOffset;
        public ushort wDefault;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct PRINTDLGEX
    {
        public uint lStructSize;
        public IntPtr hwndOwner;
        public IntPtr hDevMode;
        public IntPtr hDevNames;
        public IntPtr hDC;
        public uint Flags;
        public uint Flags2;
        public uint ExclusionFlags;
        public uint nPageRanges;
        public uint nMaxPageRanges;
        public IntPtr lpPageRanges;
        public uint nMinPage;
        public uint nMaxPage;
        public uint nCopies;
        public IntPtr hInstance;
        public IntPtr lpPrintTemplateName;
        public IntPtr lpCallback;
        public uint nPropertyPages;
        public IntPtr lphPropertyPages;
        public uint nStartPage;
        public uint dwResultAction;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    internal struct JOB_INFO_2
    {
        public int JobId;
        public string? pPrinterName;
        public string? pMachineName;
        public string? pUserName;
        public string? pDocument;
        public string? pNotifyName;
        public string? pDatatype;
        public string? pPrintProcessor;
        public string? pParameters;
        public string? pDriverName;
        public IntPtr pDevMode;
        public string? pStatus;
        public IntPtr pSecurityDescriptor;
        public uint Status;
        public uint Priority;
        public uint Position;
        public uint StartTime;
        public uint UntilTime;
        public uint TotalPages;
        public uint Size;
        public SYSTEMTIME Submitted;
        public uint Time;
        public uint PagesPrinted;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct SYSTEMTIME
    {
        public ushort Year;
        public ushort Month;
        public ushort DayOfWeek;
        public ushort Day;
        public ushort Hour;
        public ushort Minute;
        public ushort Second;
        public ushort Milliseconds;
    }

    [LibraryImport(WinSpool, EntryPoint = "EnumPrintersW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool EnumPrinters(
        PrinterEnumFlags Flags,
        string? Name,
        uint Level,
        IntPtr pPrinterEnum,
        uint cbBuf,
        out uint pcbNeeded,
        out uint pcReturned);

    [LibraryImport(WinSpool, EntryPoint = "OpenPrinterW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool OpenPrinter(string pPrinterName, out IntPtr phPrinter, IntPtr pDefault);

    [LibraryImport(WinSpool, SetLastError = true)]
    internal static partial int ClosePrinter(IntPtr hPrinter);

    [LibraryImport(WinSpool, EntryPoint = "GetDefaultPrinterW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static unsafe partial bool GetDefaultPrinter(char* pszBuffer, ref int pcchBuffer);

    [LibraryImport(WinSpool, EntryPoint = "DeviceCapabilitiesW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    internal static partial int DeviceCapabilities(string pDevice, string? pPort, ushort fwCapability, IntPtr pOutput, IntPtr pDevMode);

    [LibraryImport("user32.dll")]
    internal static partial IntPtr GetForegroundWindow();

    [LibraryImport("user32.dll")]
    internal static partial IntPtr GetDesktopWindow();

    [LibraryImport(WinSpool, EntryPoint = "GetJobW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool GetJob(IntPtr hPrinter, uint JobId, uint Level, IntPtr pJob, uint cbBuf, out uint pcbNeeded);

    [LibraryImport(WinSpool, EntryPoint = "EnumJobsW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool EnumJobs(
        IntPtr hPrinter, uint FirstJob, uint NoJobs, uint Level, IntPtr pJob, uint cbBuf, out uint pcbNeeded, out uint pcReturned);

    [LibraryImport(WinSpool, EntryPoint = "SetJobW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool SetJob(IntPtr hPrinter, uint JobId, uint Level, IntPtr pJob, uint Command);

    [LibraryImport(WinSpool, EntryPoint = "DocumentPropertiesW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    internal static partial int DocumentProperties(IntPtr hwnd, IntPtr hPrinter, string pDeviceName, IntPtr pDevModeOutput, IntPtr pDevModeInput, int fMode);

    [LibraryImport("comdlg32.dll", EntryPoint = "PrintDlgExW", SetLastError = true)]
    internal static partial int PrintDlgEx(ref PRINTDLGEX dialog);

    [LibraryImport("kernel32.dll", EntryPoint = "GlobalLock", SetLastError = true)]
    internal static partial IntPtr GlobalLock(IntPtr hMem);

    [LibraryImport("kernel32.dll", EntryPoint = "GlobalUnlock", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool GlobalUnlock(IntPtr hMem);

    [LibraryImport("kernel32.dll", EntryPoint = "GlobalFree", SetLastError = true)]
    internal static partial IntPtr GlobalFree(IntPtr hMem);

    [LibraryImport("kernel32.dll", EntryPoint = "GlobalAlloc", SetLastError = true)]
    internal static partial IntPtr GlobalAlloc(uint uFlags, nuint dwBytes);

    [LibraryImport(WinSpool, EntryPoint = "FindFirstPrinterChangeNotification", SetLastError = true)]
    internal static partial IntPtr FindFirstPrinterChangeNotification(IntPtr hPrinter, uint fdwFlags, uint fdwOptions, IntPtr pPrinterNotifyOptions);

    [LibraryImport(WinSpool, EntryPoint = "FindNextPrinterChangeNotification", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool FindNextPrinterChangeNotification(IntPtr hChange, out uint pdwChange, IntPtr pNotifyOptions, IntPtr ppdwData);

    [LibraryImport(WinSpool, EntryPoint = "FindClosePrinterChangeNotification", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool FindClosePrinterChangeNotification(IntPtr hChange);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    internal static partial uint WaitForSingleObject(IntPtr hHandle, uint dwMilliseconds);

    internal static IReadOnlyList<Win32Printer> EnumeratePrinters()
    {
        // PRINTER_ENUM_SHARED would not add the shared printers but leave out all others.
        var flags = PrinterEnumFlags.PRINTER_ENUM_LOCAL | PrinterEnumFlags.PRINTER_ENUM_CONNECTIONS;
        const uint level = 2;

        if (!EnumPrinters(flags, null, level, IntPtr.Zero, 0, out var bytesNeeded, out _))
        {
            var error = Marshal.GetLastWin32Error();
            if (error != 122) // ERROR_INSUFFICIENT_BUFFER
            {
                throw new Win32Exception(error, "EnumPrinters failed to compute buffer size.");
            }
        }

        if (bytesNeeded == 0)
        {
            return Array.Empty<Win32Printer>();
        }

        var buffer = Marshal.AllocHGlobal((nint)bytesNeeded);
        try
        {
            if (!EnumPrinters(flags, null, level, buffer, bytesNeeded, out _, out var returned))
            {
                throw new Win32Exception(Marshal.GetLastWin32Error(), "EnumPrinters failed.");
            }

            var defaultName = GetDefaultPrinterName();
            var printers = new List<Win32Printer>((int)returned);
            var structSize = Marshal.SizeOf<PRINTER_INFO_2>();
            var current = buffer;
            for (var i = 0; i < returned; i++)
            {
                var info = Marshal.PtrToStructure<PRINTER_INFO_2>(current);
                if (info.pPrinterName is not null)
                {
                    printers.Add(new Win32Printer(
                        info.pPrinterName,
                        info.pDriverName ?? string.Empty,
                        info.pPortName ?? string.Empty,
                        info.pLocation ?? string.Empty,
                        info.pComment ?? string.Empty,
                        (PrinterAttributes)info.Attributes,
                        (PrinterStatus)info.Status,
                        string.Equals(info.pPrinterName, defaultName, StringComparison.OrdinalIgnoreCase)));
                }

                current = IntPtr.Add(current, structSize);
            }

            return printers;
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    /// <summary>The user's default printer. The attributes from <c>EnumPrinters</c> do not say it reliably.</summary>
    private static unsafe string? GetDefaultPrinterName()
    {
        var length = 0;
        GetDefaultPrinter(null, ref length);
        if (length <= 0)
        {
            return null;
        }

        var buffer = new char[length];
        fixed (char* pointer = buffer)
        {
            return GetDefaultPrinter(pointer, ref length) ? new string(pointer) : null;
        }
    }

    internal static string GetLastErrorMessage()
    {
        var error = Marshal.GetLastWin32Error();
        return new Win32Exception(error).Message;
    }

    internal readonly record struct Win32Printer(
        string Name,
        string DriverName,
        string Port,
        string Location,
        string Comment,
        PrinterAttributes Attributes,
        PrinterStatus Status,
        bool IsDefault)
    {
        /// <summary>Whether the spooler expects to print. A paused printer counts as offline, like in the CUPS adapter.</summary>
        public bool IsOnline =>
            !Attributes.HasFlag(PrinterAttributes.PRINTER_ATTRIBUTE_WORK_OFFLINE)
            && (Status & (PrinterStatus.PRINTER_STATUS_PAUSED | PrinterStatus.PRINTER_STATUS_OFFLINE
                | PrinterStatus.PRINTER_STATUS_NOT_AVAILABLE | PrinterStatus.PRINTER_STATUS_SERVER_OFFLINE)) == 0;

        public bool IsNetwork => Attributes.HasFlag(PrinterAttributes.PRINTER_ATTRIBUTE_NETWORK);
    }

    internal const int DM_ORIENTATION = 0x00000001;
    internal const int DM_PAPERSIZE = 0x00000002;
    internal const int DM_COPIES = 0x00000100;
    internal const int DM_COLOR = 0x00000800;
    internal const int DM_DUPLEX = 0x00001000;

    internal const short DMORIENT_PORTRAIT = 1;
    internal const short DMORIENT_LANDSCAPE = 2;

    internal const short DMDUP_SIMPLEX = 1;
    internal const short DMDUP_VERTICAL = 2; // binds along the long edge
    internal const short DMDUP_HORIZONTAL = 3; // binds along the short edge

    internal const short DMCOLOR_MONOCHROME = 1;
    internal const short DMCOLOR_COLOR = 2;

    internal const uint JOB_CONTROL_DELETE = 5;

    internal const int DM_OUT_BUFFER = 0x00000002;

    internal const ushort DC_PAPERS = 2;
    internal const ushort DC_PAPERSIZE = 3;
    internal const ushort DC_DUPLEX = 7;
    internal const ushort DC_PAPERNAMES = 16;
    internal const ushort DC_COPIES = 18;
    internal const ushort DC_COLORDEVICE = 32;

    internal const uint PD_ALLPAGES = 0x00000000;
    internal const uint PD_SELECTION = 0x00000001;
    internal const uint PD_PAGENUMS = 0x00000002;
    internal const uint PD_NOSELECTION = 0x00000004;
    internal const uint PD_PRINTTOFILE = 0x00000020;
    internal const uint PD_COLLATE = 0x00000010;
    internal const uint PD_USEDEVMODECOPIESANDCOLLATE = 0x00040000;
    internal const uint PD_RETURNDEFAULT = 0x00000400;
    internal const uint PD_RETURNDC = 0x00000100;

    internal const uint PD_RESULT_CANCEL = 0;
    internal const uint PD_RESULT_PRINT = 1;
    internal const uint PD_RESULT_APPLY = 2;

    internal const uint GMEM_FIXED = 0x0000;
    internal const uint GMEM_MOVEABLE = 0x0002;
    internal const uint GMEM_ZEROINIT = 0x0040;

    internal const uint START_PAGE_GENERAL = 0xFFFFFFFF;

    internal const uint WAIT_OBJECT_0 = 0x00000000;
    internal const uint WAIT_TIMEOUT = 0x00000102;
    internal const uint INFINITE = 0xFFFFFFFF;

    internal const uint PRINTER_CHANGE_ADD_JOB = 0x00000100;
    internal const uint PRINTER_CHANGE_SET_JOB = 0x00000200;
    internal const uint PRINTER_CHANGE_DELETE_JOB = 0x00000400;
    internal const uint PRINTER_CHANGE_WRITE_JOB = 0x00000800;
    internal const uint PRINTER_CHANGE_JOB = PRINTER_CHANGE_ADD_JOB | PRINTER_CHANGE_SET_JOB | PRINTER_CHANGE_DELETE_JOB | PRINTER_CHANGE_WRITE_JOB;
}
#pragma warning restore CS0649
