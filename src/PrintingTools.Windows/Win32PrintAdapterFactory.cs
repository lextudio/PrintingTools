using System;
using PrintingTools.Core;
using PrintingTools.Core.Rendering;

namespace PrintingTools.Windows;

public sealed class Win32PrintAdapterFactory
{
    private readonly IPrintRenderService? _renderService;

    /// <param name="renderService">
    /// The UI layer's renderer. Required to submit jobs or export documents; queue discovery and capability
    /// inspection work without it.
    /// </param>
    public Win32PrintAdapterFactory(IPrintRenderService? renderService = null) => _renderService = renderService;

    public bool IsSupported => OperatingSystem.IsWindows();

    public IPrintAdapter? CreateAdapter()
    {
        if (!IsSupported)
        {
            return null;
        }

        return new Win32PrintAdapter(_renderService);
    }
}
