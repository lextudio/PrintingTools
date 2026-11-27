using System;

namespace PrintingTools.Core;

using PrintingTools.Core.Pagination;
using PrintingTools.Core.Rendering;

public sealed class PrintingToolsOptions
{
    public bool EnablePreview { get; set; } = true;

    public Func<IPrintAdapter>? AdapterFactory { get; set; }

    /// <summary>
    /// Gets or sets the UI layer's renderer for page content (bitmaps, XPS, PDF). Core and the platform adapters
    /// never draw; adapters that need rendered output take it from here.
    /// </summary>
    public IPrintRenderService? RenderService { get; set; }

    public Action<PrintDiagnosticEvent>? DiagnosticSink { get; set; }

    public PrintTicketModel DefaultTicket { get; set; } = PrintTicketModel.CreateDefault();

    public IPrintPaginator DefaultPaginator { get; set; } = DefaultPrintPaginator.Instance;

    public PrintingToolsOptions Clone() =>
        new()
        {
            EnablePreview = EnablePreview,
            AdapterFactory = AdapterFactory,
            RenderService = RenderService,
            DiagnosticSink = DiagnosticSink,
            DefaultTicket = DefaultTicket.Clone(),
            DefaultPaginator = DefaultPaginator
        };
}
