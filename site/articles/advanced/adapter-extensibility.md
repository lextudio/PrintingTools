---
title: "Adapter Extensibility"
---

# Adapter Extensibility

| To | Implement | Set it with |
| --- | --- | --- |
| Print through another system | <xref:PrintingTools.Core.IPrintAdapter> | `PrintingToolsOptions.AdapterFactory` |
| Accept finished documents | <xref:PrintingTools.Core.IPrintDocumentSubmitter>, on the adapter | |
| List and cancel jobs | <xref:PrintingTools.Core.IPrintJobAdapter>, on the adapter | |
| Print content of another UI framework | <xref:PrintingTools.Core.IPrintContent> and <xref:PrintingTools.Core.Rendering.IPrintRenderService> | The adapter factory and `PrintingToolsOptions.RenderService` |
| Change how documents become pages | <xref:PrintingTools.Core.Pagination.IPrintPaginator> | `PrintingToolsOptions.DefaultPaginator` |

## Paginators

This paginator prints only the odd pages:

```csharp
using PrintingTools.Core;
using PrintingTools.Core.Pagination;

public sealed class OddPagesPaginator : IPrintPaginator
{
    public IReadOnlyList<PrintPage> Paginate(PrintDocument document, PrintOptions options, CancellationToken cancellationToken = default) =>
        DefaultPrintPaginator.Instance.Paginate(document, options, cancellationToken)
            .Where((_, index) => index % 2 == 0)
            .ToList();
}
```

The page range and the N-up, booklet and poster layouts are applied after the paginator.

## Renderers

A renderer receives pages that are already arranged. Besides its own content it has to draw what pagination creates:

| Content | How to draw it |
| --- | --- |
| Your own content | Clip to `PrintPage.Metrics.ContentRect`, apply `Metrics.GetContentTransform()` |
| <xref:PrintingTools.Core.NUpSheetContent> | Each tile in its `Bounds`, with the metrics of the tile |
| <xref:PrintingTools.Core.PosterTileContent> | Clip to `ContentClip`, move to its corner, apply `GetSourceTransform()` |
| <xref:PrintingTools.Core.BlankPageContent> | An empty page |

- `CanRender` must return true for every type the renderer draws, including these.
- Return an empty array from `CreatePdf` or `CreateXps` when the format is not supported. The CUPS adapter needs the PDF and the
  Windows adapter the XPS.

`PageComposer` in `PrintingTools.Documents` is a complete example.

## Related

- [Architecture and Service Model](../concepts/architecture-and-service-model.md)
- [API Coverage Index](../reference/api-coverage-index.md)
